import { useCallback, useEffect, useRef, useState } from "react";
import {
  ApiError, ESTADOS_ACTIVOS, listarBandeja, restriccionesSinRemapear, restriccionesVigentes,
  type Bandeja, type FiltroBandeja, type IncidenteEquipo, type RestriccionSinRemapear, type RestriccionVigente,
} from "@/Application/Services/alertaEquipo";
import { RESULTADO_TEXTO, listarOrdenesAbiertas, nombreCuadrilla, type EjecucionOrden, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { conectarOperacion, type ConexionOperacion, type EstadoConexion, type EventoOperacion } from "@/Infrastructure/Realtime/operacionHub";

/** Wait after a burst of hub events before reloading the lists once. */
export const SALA_RECARGA_MS = 300;
export const SALA_MAPA_PAGE_SIZE = 200;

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

/**
 * State of the Sala de situación (PT-21): the inbox with its filters, the map of pending and active incidents, the
 * active and un-remapped restrictions, and the live hub `/hubs/operacion` that keeps them in sync. With `ordenes`
 * (Validador or Administrador, T23) it also loads every open crew order for the map and reacts to the order events.
 */
export function useSala({ ordenes = false }: { ordenes?: boolean } = {}) {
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

  const recargar = useCallback(() => setVersion((value) => value + 1), []);

  useEffect(() => {
    let activo = true;
    setCargando(true);
    listarBandeja({ ...filtro, page: 1 })
      .then((result) => { if (activo) { setBandeja(result); setError(""); } })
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

  useEffect(() => {
    let timer: number | undefined;
    const programar = () => { window.clearTimeout(timer); timer = window.setTimeout(recargar, SALA_RECARGA_MS); };
    const onEvento = (nombre: EventoOperacion, payload: unknown) => {
      if (nombre === "IncidenteReportado") {
        const incidente = (payload as { incidente?: IncidenteEquipo }).incidente;
        if (!incidente) return;
        setAnuncio(`Nuevo reporte: ${incidente.tipo ?? "incidente"} (${incidente.codigoSeguimiento}).`);
        setNuevos((previous) => [incidente.id, ...previous]);
        setMapa((previous) => (previous.some((item) => item.id === incidente.id) ? previous : [incidente, ...previous]));
        if (coincide(filtroRef.current, incidente))
          setBandeja((previous) => (previous && !previous.items.some((item) => item.id === incidente.id) ? { ...previous, items: [incidente, ...previous.items], total: previous.total + 1 } : previous));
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
    const conexion = conectarOperacion({ onEvento, onEstado: setConexion, onReconectado: recargar });
    conexionRef.current = conexion;
    return () => {
      window.clearTimeout(timer);
      conexionRef.current = null;
      void conexion.detener();
    };
  }, [recargar]);

  const cargarMas = useCallback(async () => {
    if (!bandeja) return;
    try {
      const siguiente = await listarBandeja({ ...filtroRef.current, page: bandeja.page + 1 });
      setBandeja((previous) => previous && { ...siguiente, items: [...previous.items, ...siguiente.items.filter((item) => !previous.items.some((p) => p.id === item.id))] });
    } catch (cause) {
      setError(mensaje(cause, "No pudimos cargar más incidentes."));
    }
  }, [bandeja]);

  return {
    filtro, setFiltro, bandeja, cargando, error, mapa, vigentes, sinRemapear, grafoNoDisponible, conexion, anuncio, setAnuncio, nuevos, cambio,
    ordenesAbiertas, cambioOrden, version, recargar, cargarMas, reconectar: () => void conexionRef.current?.reintentar(),
  };
}
