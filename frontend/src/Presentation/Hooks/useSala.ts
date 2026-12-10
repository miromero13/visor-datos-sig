import { useCallback, useEffect, useRef, useState } from "react";
import {
  ApiError, ESTADOS_ACTIVOS, listarBandeja, listarDuplicados, restriccionesSinRemapear, restriccionesVigentes,
  type Bandeja, type FiltroBandeja, type IncidenteEquipo, type ParDuplicado, type RestriccionSinRemapear, type RestriccionVigente,
} from "@/Application/Services/alertaEquipo";
import { RESULTADO_TEXTO, listarOrdenesAbiertas, nombreCuadrilla, type EjecucionOrden, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { listarEventosSala, type EventoOperacionGuardado } from "@/Application/Services/alertaSala";
import { EVENTOS_OPERACION, conectarOperacion, type ConexionOperacion, type EstadoConexion, type EventoOperacion } from "@/Infrastructure/Realtime/operacionHub";

/** Wait after a burst of hub events before reloading the lists once. */
export const SALA_RECARGA_MS = 300;
export const SALA_MAPA_PAGE_SIZE = 200;
/** Most entries kept in the live events feed; the oldest are dropped. */
export const SALA_EVENTOS_MAX = 100;

export type GrupoEvento = "reportes" | "restricciones" | "cuadrillas" | "lluvia";
/**
 * One hub event as shown in «Eventos en vivo» (T41b). With `historial` the feed starts with the persisted events of the
 * last 6 h (C5, T58). A live delivery and its persisted copy are listed once: the hub payload carries no id of its own, so
 * the publication is identified by its event name and payload (`claveEvento`).
 */
export interface EventoSala { id: string; at: string; grupo: GrupoEvento; titulo: string; detalle: string | null; idIncidente: string | null; idOrden: string | null }
/** A live delivery within this time of an already listed copy of the same publication is the same event. */
export const SALA_DEDUPE_MS = 120_000;
export const FALLO_HISTORIAL = "No pudimos cargar los eventos de las últimas 6 horas.";

const mensaje = (cause: unknown, fallback: string) => (cause instanceof Error && cause.message ? cause.message : fallback);
const coincide = (filtro: FiltroBandeja, incidente: IncidenteEquipo) =>
  filtro.estados.includes(incidente.estado) && (!filtro.categoria || incidente.categoria === filtro.categoria) && (!filtro.idTipo || incidente.idTipo === filtro.idTipo);

/** Announcement of a crew execution pushed by the hub: a Resuelto closes the order, anything else needs attention. */
export function textoEjecucion(orden: OrdenEquipo, ejecucion: EjecucionOrden): string {
  const quien = orden.cuadrilla ? nombreCuadrilla(orden.cuadrilla.nombre) : "La cuadrilla";
  const cual = orden.incidente ? `la orden de ${orden.incidente.codigoSeguimiento}` : "una orden preventiva";
  return ejecucion.resultado === "Resuelto"
    ? `${quien} resolvió ${cual}.`
    : `${quien} registró «${RESULTADO_TEXTO[ejecucion.resultado] ?? ejecucion.resultado}» en ${cual}: necesita atención.`;
}

const texto = (value: unknown) => (typeof value === "string" && value.trim() ? value.trim() : null);
const unir = (...partes: Array<string | null>) => partes.filter((p): p is string => !!p).join(" · ") || null;

/**
 * Readable names of the API codes the feed shows (plan phase 13): category names as the API itself names them
 * (`CategoriasIncidente.Nombre`) and the restriction kinds with their accent. Unknown values pass through unchanged.
 */
const LEGIBLE: Record<string, string> = {
  AguaDrenaje: "Agua y drenaje",
  TransitoVias: "Tránsito y vías",
  ServiciosLimpieza: "Servicios y limpieza",
  Riesgo: "Riesgo",
  Inundacion: "Inundación",
  Bloqueo: "Bloqueo",
  Penalizacion: "Penalización",
};
const legible = (valor: unknown) => {
  const t = texto(valor);
  return t ? LEGIBLE[t] ?? t : null;
};
/** Where an incident is, from the API fields `calle` and `barrio` (optional, never invented). */
const lugarDe = (incidente: { calle?: unknown; barrio?: unknown } | null | undefined) => unir(texto(incidente?.calle), texto(incidente?.barrio));

/** Incident the Sala already has (inbox or map), to name the street of an event whose payload carries only the id. */
export type BuscarIncidente = (id: string) => Partial<IncidenteEquipo> | undefined;

/** Feed entry of a hub event, built only from the payload fields that exist (plus the street of a known incident). */
export function eventoDeOperacion(nombre: EventoOperacion, payload: unknown, buscar?: BuscarIncidente): Omit<EventoSala, "id" | "at"> {
  const datos = (payload && typeof payload === "object" ? payload : {}) as Record<string, unknown>;
  const base = { detalle: null, idIncidente: null, idOrden: null };
  const conocido = (id: string | null) => (id ? buscar?.(id) : undefined);
  switch (nombre) {
    case "IncidenteReportado":
    case "IncidenteValidado": {
      const incidente = (datos.incidente ?? {}) as Partial<IncidenteEquipo>;
      const reportado = nombre === "IncidenteReportado";
      const lugar = lugarDe(incidente);
      return {
        ...base, grupo: "reportes",
        titulo: reportado ? `Nuevo reporte · ${texto(incidente.tipo) ?? "Incidente"}` : "Incidente validado",
        detalle: reportado ? unir(texto(incidente.codigoSeguimiento), lugar ?? legible(incidente.categoria)) : unir(texto(incidente.codigoSeguimiento), lugar),
        idIncidente: texto(incidente.id),
      };
    }
    case "IncidenteEstadoCambiado": {
      const id = texto(datos.id);
      return {
        ...base, grupo: "reportes", titulo: unir("Estado actualizado", texto(datos.estado))!,
        detalle: unir(texto(datos.codigoSeguimiento), lugarDe(datos) ?? lugarDe(conocido(id))), idIncidente: id,
      };
    }
    case "RestriccionActivada":
    case "RestriccionLevantada": {
      const idIncidente = texto(datos.idIncidente);
      const incidente = conocido(idIncidente);
      const lista = Array.isArray(datos.restricciones) ? (datos.restricciones as Array<Record<string, unknown> | null>) : [];
      const tipos = [...new Set([datos.tipo, ...lista.map((r) => r?.tipo)].map(legible).filter((t): t is string => !!t))];
      const calles = [...new Set(lista.map((r) => unir(texto(r?.calle) ?? texto(r?.nombre), texto(r?.barrio))).filter((c): c is string => !!c))];
      const tramos = lista.length || (datos.idTramo !== undefined && datos.idTramo !== null ? 1 : 0);
      // The street of the segment when the payload names it, else the street of the incident, else how many segments.
      const lugar = (calles.length === 1 ? calles[0] : null) ?? lugarDe(incidente) ?? (tramos ? (tramos === 1 ? "1 tramo" : `${tramos} tramos`) : null);
      return {
        ...base, grupo: "restricciones", titulo: nombre === "RestriccionActivada" ? "Restricción activada" : "Restricción levantada",
        detalle: unir(tipos.join(" y ") || null, lugar, texto(datos.codigo) ?? texto(incidente?.codigoSeguimiento)), idIncidente,
      };
    }
    case "OrdenCuadrillaActualizada":
    case "EjecucionCuadrillaRegistrada": {
      const orden = (nombre === "OrdenCuadrillaActualizada" ? datos : datos.orden ?? {}) as Partial<OrdenEquipo>;
      const ejecucion = nombre === "EjecucionCuadrillaRegistrada" ? (datos.ejecucion as EjecucionOrden | undefined) : undefined;
      const codigo = texto(orden.incidente?.codigoSeguimiento);
      const ids = { idIncidente: texto(orden.incidente?.id), idOrden: texto(orden.id) };
      if (nombre === "EjecucionCuadrillaRegistrada")
        return ejecucion && orden.id
          ? { ...base, ...ids, grupo: "cuadrillas", titulo: textoEjecucion(orden as OrdenEquipo, ejecucion), detalle: texto(ejecucion.observacion) }
          : { ...base, ...ids, grupo: "cuadrillas", titulo: "Ejecución registrada", detalle: codigo };
      const quien = orden.cuadrilla ? nombreCuadrilla(orden.cuadrilla.nombre) : null;
      return { ...base, ...ids, grupo: "cuadrillas", titulo: unir(`Orden ${texto(orden.estado) ?? "actualizada"}`, quien)!, detalle: codigo };
    }
    case "AlertaLluviaActualizada":
      return { ...base, grupo: "lluvia", titulo: "Alerta de lluvia", detalle: texto(datos.mensaje) };
    // Crew GPS (C7): positions are not listed in the feed (see `onEvento`); the end of a shift is.
    case "PosicionCuadrillaActualizada":
      return { ...base, grupo: "cuadrillas", titulo: "Posición de cuadrilla", detalle: texto(datos.nombre) };
    case "TurnoCuadrillaTerminado":
      return { ...base, grupo: "cuadrillas", titulo: "Turno de cuadrilla terminado", detalle: texto(datos.nombre) };
  }
}

let secuenciaEvento = 0;

/** Stable JSON (sorted keys) of a payload, so two deliveries of the same publication compare equal. */
function estable(valor: unknown): string {
  if (Array.isArray(valor)) return `[${valor.map(estable).join(",")}]`;
  if (valor && typeof valor === "object")
    return `{${Object.keys(valor as Record<string, unknown>).sort().map((k) => `${JSON.stringify(k)}:${estable((valor as Record<string, unknown>)[k])}`).join(",")}}`;
  return JSON.stringify(valor) ?? "null";
}
export const claveEvento = (nombre: string, payload: unknown) => `${nombre}|${estable(payload)}`;
const esEventoOperacion = (tipo: string): tipo is EventoOperacion => (EVENTOS_OPERACION as readonly string[]).includes(tipo);

/** Feed entries of the persisted events (C5) with their publication key; unknown event names and crew positions are skipped. */
export function eventosDeHistorial(items: EventoOperacionGuardado[], buscar?: BuscarIncidente): Array<{ evento: EventoSala; clave: string }> {
  return items.flatMap((item) => {
    if (!esEventoOperacion(item.tipo) || item.tipo === "PosicionCuadrillaActualizada") return [];
    return [{ evento: { id: `srv-${item.id}`, at: item.ocurridoEn, ...eventoDeOperacion(item.tipo, item.datos, buscar) }, clave: claveEvento(item.tipo, item.datos) }];
  });
}

/**
 * State of the Sala de situación (PT-21): the inbox with its filters, the map of pending and active incidents, the
 * active and un-remapped restrictions, and the live hub `/hubs/operacion` that keeps them in sync. With `ordenes`
 * (Validador or Administrador, T23) it also loads every open crew order for the map and reacts to the order events; with
 * `duplicados` (same roles, T53) the suggested duplicate pairs of `GET /api/incidentes/duplicados` (C3).
 */
export function useSala({ ordenes = false, duplicados: conDuplicados = false, historial = false, alEvento }: {
  ordenes?: boolean;
  duplicados?: boolean;
  /** Seed «Eventos en vivo» with `GET /api/sala/eventos` (C5; Validador or Administrador), again after a reconnection. */
  historial?: boolean;
  /** Every hub event, crew positions included (C7 markers), before the Sala handles it. */
  alEvento?: (nombre: EventoOperacion, payload: unknown) => void;
} = {}) {
  const [filtro, setFiltro] = useState<FiltroBandeja>({ estados: ["Pendiente"], categoria: null, idTipo: null });
  const [bandeja, setBandeja] = useState<Bandeja | null>(null);
  const [cargando, setCargando] = useState(true);
  const [error, setError] = useState("");
  const [mapa, setMapa] = useState<IncidenteEquipo[]>([]);
  const [vigentes, setVigentes] = useState<RestriccionVigente[] | null>(null);
  const [sinRemapear, setSinRemapear] = useState<RestriccionSinRemapear[] | null>(null);
  const [grafoNoDisponible, setGrafoNoDisponible] = useState(false);
  const [conexion, setConexion] = useState<EstadoConexion>("conectando");
  const [anuncio, setAnuncio] = useState("");
  // P12: live announcements clear themselves after 6 s so they never stay stuck over the map.
  useEffect(() => {
    if (!anuncio) return;
    const timer = window.setTimeout(() => setAnuncio(""), 6000);
    return () => window.clearTimeout(timer);
  }, [anuncio]);
  const [nuevos, setNuevos] = useState<string[]>([]);
  /** Incident changed by someone else (hub): the open detail reloads when it is the same id. */
  const [cambio, setCambio] = useState<{ id: string; n: number } | null>(null);
  const [version, setVersion] = useState(0);
  /** Open crew orders (Asignada, Observada); null until loaded or when the role cannot list them. */
  const [ordenesAbiertas, setOrdenesAbiertas] = useState<OrdenEquipo[] | null>(null);
  /** Order changed (hub): the open order detail reloads when it is the same id. */
  const [cambioOrden, setCambioOrden] = useState<{ id: string; n: number } | null>(null);
  const filtroRef = useRef(filtro);
  filtroRef.current = filtro;
  const conexionRef = useRef<ConexionOperacion | null>(null);
  /** Suggested duplicate pairs (C3); null until loaded or when the role cannot list them. */
  const [duplicados, setDuplicados] = useState<ParDuplicado[] | null>(null);
  const [errorDuplicados, setErrorDuplicados] = useState("");
  /** Live events feed, newest first (T41b), seeded from the last 6 h with `historial` (C5). */
  const [eventos, setEventos] = useState<EventoSala[]>([]);
  const [historialCargado, setHistorialCargado] = useState(false);
  const [errorHistorial, setErrorHistorial] = useState("");
  const [semilla, setSemilla] = useState(0);
  const alEventoRef = useRef(alEvento);
  alEventoRef.current = alEvento;
  /** Publication key of each listed entry (by id), to list a publication once. */
  const claves = useRef(new Map<string, string>());
  /** D8: ask the pending inbox by type priority until the API refuses `orden=prioridad` (400, an older API). */
  const porPrioridad = useRef(true);
  /** The inbox on screen came ordered by priority: a live report then waits for the API to place it. */
  const ordenada = useRef(false);
  /** Incidents the Sala knows (inbox and map), so an event that carries only an id can name its street. */
  const conocidos = useRef(new Map<string, IncidenteEquipo>());
  conocidos.current = new Map([...mapa, ...(bandeja?.items ?? [])].map((i) => [i.id, i]));
  const buscarIncidente = useCallback<BuscarIncidente>((id) => conocidos.current.get(id), []);

  const recargar = useCallback(() => setVersion((value) => value + 1), []);

  useEffect(() => {
    let activo = true;
    setCargando(true);
    const soloPendientes = filtro.estados.length === 1 && filtro.estados[0] === "Pendiente";
    const conOrden = porPrioridad.current && soloPendientes;
    listarBandeja(conOrden ? { ...filtro, page: 1, orden: "prioridad" } : { ...filtro, page: 1 })
      .then((result) => ({ result, porOrden: conOrden }))
      .catch((cause) => {
        if (!conOrden || !(cause instanceof ApiError) || cause.status !== 400) throw cause;
        // An API without D8 refuses the order: keep the previous order from now on.
        porPrioridad.current = false;
        return listarBandeja({ ...filtro, page: 1 }).then((result) => ({ result, porOrden: false }));
      })
      .then(({ result, porOrden }) => { if (activo) { ordenada.current = porOrden; setBandeja(result); setError(""); } })
      .catch((cause) => { if (activo) setError(mensaje(cause, "No pudimos cargar la bandeja.")); })
      .finally(() => { if (activo) setCargando(false); });
    return () => { activo = false; };
  }, [filtro, version]);

  useEffect(() => {
    let activo = true;
    listarBandeja({ estados: ESTADOS_ACTIVOS, pageSize: SALA_MAPA_PAGE_SIZE })
      .then((result) => { if (activo) setMapa(result.items); })
      .catch(() => { /* the inbox error already tells what happened */ });
    restriccionesVigentes()
      .then((result) => { if (activo) { setVigentes(result); setGrafoNoDisponible(false); } })
      .catch((cause) => { if (activo) { setVigentes(null); setGrafoNoDisponible(cause instanceof ApiError && cause.status === 503); } });
    restriccionesSinRemapear()
      .then((result) => { if (activo) setSinRemapear(result); })
      .catch(() => { if (activo) setSinRemapear(null); });
    if (ordenes)
      listarOrdenesAbiertas()
        .then((result) => { if (activo) setOrdenesAbiertas(result); })
        .catch(() => { if (activo) setOrdenesAbiertas(null); });
    return () => { activo = false; };
  }, [version, ordenes]);

  // Duplicate pairs (C3): also read again when a new report arrives, which may pair with a pending one (T58).
  const [versionDuplicados, setVersionDuplicados] = useState(0);
  useEffect(() => {
    if (!conDuplicados) return;
    let activo = true;
    listarDuplicados()
      .then((result) => { if (activo) { setDuplicados(result); setErrorDuplicados(""); } })
      .catch((cause) => { if (activo) setErrorDuplicados(mensaje(cause, "No pudimos cargar los duplicados sugeridos.")); });
    return () => { activo = false; };
  }, [version, conDuplicados, versionDuplicados]);

  useEffect(() => {
    if (!historial) return;
    const control = new AbortController();
    listarEventosSala(undefined, control.signal)
      .then((items) => {
        if (control.signal.aborted) return;
        const historicos = eventosDeHistorial(items, buscarIncidente);
        setEventos((actuales) => {
          const ids = new Set(actuales.map((e) => e.id));
          const listadas = new Set(actuales.map((e) => claves.current.get(e.id)).filter(Boolean));
          const nuevos = historicos.filter(({ evento, clave }) => !ids.has(evento.id) && !listadas.has(clave));
          nuevos.forEach(({ evento, clave }) => claves.current.set(evento.id, clave));
          return [...actuales, ...nuevos.map((n) => n.evento)].sort((a, b) => Date.parse(b.at) - Date.parse(a.at)).slice(0, SALA_EVENTOS_MAX);
        });
        setErrorHistorial("");
      })
      .catch(() => { if (!control.signal.aborted) setErrorHistorial(FALLO_HISTORIAL); })
      .finally(() => { if (!control.signal.aborted) setHistorialCargado(true); });
    return () => control.abort();
  }, [historial, semilla, buscarIncidente]);

  useEffect(() => {
    let timer: number | undefined;
    let timerDuplicados: number | undefined;
    const programar = () => { window.clearTimeout(timer); timer = window.setTimeout(recargar, SALA_RECARGA_MS); };
    const programarDuplicados = () => {
      window.clearTimeout(timerDuplicados);
      timerDuplicados = window.setTimeout(() => setVersionDuplicados((v) => v + 1), SALA_RECARGA_MS);
    };
    const onEvento = (nombre: EventoOperacion, payload: unknown) => {
      alEventoRef.current?.(nombre, payload);
      // A crew position arrives every few seconds: it moves markers (T58), it is not news for the feed nor a reload.
      if (nombre === "PosicionCuadrillaActualizada") return;
      const ahora = Date.now();
      const evento: EventoSala = { id: `ev-${++secuenciaEvento}-${ahora}`, at: new Date(ahora).toISOString(), ...eventoDeOperacion(nombre, payload, buscarIncidente) };
      const clave = claveEvento(nombre, payload);
      setEventos((previous) => {
        if (previous.some((e) => claves.current.get(e.id) === clave && Math.abs(ahora - Date.parse(e.at)) <= SALA_DEDUPE_MS)) return previous;
        claves.current.set(evento.id, clave);
        return [evento, ...previous].slice(0, SALA_EVENTOS_MAX);
      });
      if (nombre === "IncidenteReportado") {
        const incidente = (payload as { incidente?: IncidenteEquipo }).incidente;
        if (!incidente) return;
        setAnuncio(`Nuevo reporte: ${incidente.tipo ?? "incidente"} (${incidente.codigoSeguimiento}).`);
        programarDuplicados();
        setNuevos((previous) => [incidente.id, ...previous]);
        setMapa((previous) => (previous.some((item) => item.id === incidente.id) ? previous : [incidente, ...previous]));
        if (coincide(filtroRef.current, incidente)) {
          // Ordered by priority (D8) only the API knows its place: it waits at the end until the reload.
          const alFinal = ordenada.current;
          setBandeja((previous) => (previous && !previous.items.some((item) => item.id === incidente.id)
            ? { ...previous, items: alFinal ? [...previous.items, incidente] : [incidente, ...previous.items], total: previous.total + 1 }
            : previous));
          if (alFinal) programar();
        }
        return;
      }
      if (nombre === "OrdenCuadrillaActualizada" || nombre === "EjecucionCuadrillaRegistrada") {
        const orden = nombre === "OrdenCuadrillaActualizada" ? (payload as OrdenEquipo | null) : (payload as { orden?: OrdenEquipo } | null)?.orden;
        const ejecucion = nombre === "EjecucionCuadrillaRegistrada" ? (payload as { ejecucion?: EjecucionOrden } | null)?.ejecucion : undefined;
        if (orden && ejecucion) setAnuncio(textoEjecucion(orden, ejecucion));
        if (orden?.id) setCambioOrden((previous) => ({ id: orden.id, n: (previous?.n ?? 0) + 1 }));
        const incidente = orden?.incidente?.id;
        if (incidente) setCambio((previous) => ({ id: incidente, n: (previous?.n ?? 0) + 1 }));
        programar();
        return;
      }
      if (nombre === "TurnoCuadrillaTerminado") return;
      if (nombre === "AlertaLluviaActualizada") {
        const mensaje = (payload as { mensaje?: string } | null)?.mensaje;
        if (mensaje) setAnuncio(`Alerta de lluvia: ${mensaje}`);
        programar();
        return;
      }
      const id = (payload as { id?: string; idIncidente?: string; incidente?: { id?: string } }) ?? {};
      const afectado = id.id ?? id.idIncidente ?? id.incidente?.id;
      if (afectado) setCambio((previous) => ({ id: afectado, n: (previous?.n ?? 0) + 1 }));
      programar();
    };
    const conexion = conectarOperacion({ onEvento, onEstado: setConexion, onReconectado: () => { recargar(); setSemilla((n) => n + 1); } });
    conexionRef.current = conexion;
    return () => {
      window.clearTimeout(timer);
      window.clearTimeout(timerDuplicados);
      conexionRef.current = null;
      void conexion.detener();
    };
  }, [recargar, buscarIncidente]);

  const cargarMas = useCallback(async () => {
    if (!bandeja) return;
    try {
      const pagina = { ...filtroRef.current, page: bandeja.page + 1 };
      const siguiente = await listarBandeja(ordenada.current ? { ...pagina, orden: "prioridad" } : pagina);
      setBandeja((previous) => previous && { ...siguiente, items: [...previous.items, ...siguiente.items.filter((item) => !previous.items.some((p) => p.id === item.id))] });
    } catch (cause) {
      setError(mensaje(cause, "No pudimos cargar más incidentes."));
    }
  }, [bandeja]);

  /** A local entry of the feed (for example the accessibility recompute after validating). */
  const agregarEvento = useCallback((entrada: Omit<EventoSala, "id" | "at">) => {
    const ahora = Date.now();
    setEventos((previous) => [{ ...entrada, id: `local-${++secuenciaEvento}-${ahora}`, at: new Date(ahora).toISOString() }, ...previous].slice(0, SALA_EVENTOS_MAX));
  }, []);

  /** Takes a report out of the inbox at once (its action was confirmed; the reload that follows agrees). */
  const quitarDeBandeja = useCallback((id: string) => {
    setBandeja((previous) => (previous && previous.items.some((item) => item.id === id)
      ? { ...previous, items: previous.items.filter((item) => item.id !== id), total: Math.max(0, previous.total - 1) }
      : previous));
  }, []);

  return {
    agregarEvento, quitarDeBandeja, historialCargado, errorHistorial,
    filtro, setFiltro, bandeja, cargando, error, mapa, vigentes, sinRemapear, grafoNoDisponible, conexion, anuncio, setAnuncio, nuevos, cambio,
    ordenesAbiertas, cambioOrden, duplicados, errorDuplicados, eventos, version, recargar, cargarMas, reconectar: () => void conexionRef.current?.reintentar(),
  };
}
