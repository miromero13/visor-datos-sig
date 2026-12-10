import { useEffect, useId, useMemo, useRef, useState, type KeyboardEvent, type ReactNode, type SyntheticEvent } from "react";
import { textoLugar, type IncidenteEquipo } from "@/Application/Services/alertaEquipo";
import { nombreCuadrilla, type OrdenEquipo } from "@/Application/Services/alertaCuadrillas";
import { ADDRESS_SEARCH_MIN_LENGTH, searchAddresses, type AddressResult } from "@/Infrastructure/Maps/photon";
import { horaLaPaz } from "./Conexion/horaLaPaz";

/**
 * «Buscar o ejecutar…» command palette of the Sala (design 01, T41c; groups of T54, S29 item 13). Only real data, passed
 * in: the Sala's actions, pending and other reports, current restrictions, streets (C2 search), neighbourhoods and places
 * (Photon on maps.devhooh.com), services, crews, orders and layers. Accent-insensitive token search with <mark>.
 */

export interface AccionPaleta { id: string; etiqueta: string; atajo?: string; ejecutar: () => void }
/** A current restriction (`GET /api/restricciones/vigentes?geometria=1`), with the street name when the Sala knows it. */
export interface RestriccionPaleta { idTramo: number; tipo: string; factor: number | null; hasta: string | null; geometria?: GeoJSON.LineString | null; nombre?: string | null }
/** A street segment of the C2 search (`GET /api/tramos/buscar`). */
export interface CallePaleta { idTramo: number; nombre: string; barrio?: string | null; clase?: string | null; distanciaM?: number | null; geometria?: GeoJSON.LineString | null }
export interface ServicioPaleta { id: string; nombre: string; tipo: string; lat: number; lon: number }
/** A crew (C7 `GET /api/cuadrillas/en-turno`, or the active Cuadrilla accounts until then). */
export interface CuadrillaPaleta { idCuenta: string; nombre: string | null; codigo?: string | null; estado?: string | null; lat?: number | null; lon?: number | null }
export interface CapaPaleta { id: string; etiqueta: string; visible: boolean }

/** Pause after the last keystroke before asking Photon. */
export const PALETA_DEBOUNCE_MS = 250;
/** Minimum query for the street search (C2). */
export const PALETA_CALLES_MIN = 2;
const MAX_POR_GRUPO = 8;

interface Resultado { clave: string; etiqueta: string; detalle?: string; atajo?: string; ejecutar: () => void }
interface Grupo { nombre: string; items: Resultado[] }
type Busqueda<T> = { estado: "inactivo" | "buscando" } | { estado: "listo"; items: T[] } | { estado: "error" };
type Lugares = Busqueda<AddressResult>;

const normalizar = (texto: string) => texto.normalize("NFD").replace(/[\u0300-\u036f]/g, "").toLowerCase();
const coincide = (tokens: string[], ...campos: Array<string | null | undefined>) => {
  const pajar = normalizar(campos.filter(Boolean).join(" "));
  return tokens.every((t) => pajar.includes(t));
};

/** Segments of `texto` with every occurrence of the (normalized) tokens marked, ignoring accents and case. */
export function partesResaltadas(texto: string, tokens: string[]): Array<{ texto: string; marca: boolean }> {
  const marcas = new Array<boolean>(texto.length).fill(false);
  // Normalized text with, for each normalized character, the index of its original character.
  let plano = "";
  const origen: number[] = [];
  for (let i = 0; i < texto.length; i++) {
    const n = normalizar(texto[i]);
    plano += n;
    for (let j = 0; j < n.length; j++) origen.push(i);
  }
  for (const token of tokens.filter(Boolean)) {
    for (let i = plano.indexOf(token); i >= 0; i = plano.indexOf(token, i + 1)) {
      for (let j = i; j < i + token.length; j++) marcas[origen[j]] = true;
    }
  }
  const partes: Array<{ texto: string; marca: boolean }> = [];
  for (let i = 0; i < texto.length; i++) {
    const ultima = partes[partes.length - 1];
    if (ultima && ultima.marca === marcas[i]) ultima.texto += texto[i];
    else partes.push({ texto: texto[i], marca: marcas[i] });
  }
  return partes;
}

const resaltar = (texto: string, tokens: string[]): ReactNode =>
  partesResaltadas(texto, tokens).map((p, i) => (p.marca ? <mark key={i} className="bg-transparent font-bold text-[var(--a-acento)]">{p.texto}</mark> : p.texto));

const ESTADO_CUADRILLA: Record<string, string> = { EnRuta: "en ruta", EnTurno: "en turno", SinConexion: "sin conexión" };
const CLASE_VIA_ES: Record<string, string> = {
  motorway: "Autopista", motorway_link: "Enlace de autopista",
  trunk: "Vía troncal", trunk_link: "Enlace troncal",
  primary: "Avenida principal", primary_link: "Enlace principal",
  secondary: "Avenida secundaria", secondary_link: "Enlace secundario",
  tertiary: "Calle colectora", tertiary_link: "Enlace colector",
  residential: "Calle residencial", unclassified: "Calle local",
  service: "Vía de servicio", living_street: "Calle peatonal",
};
const textoClaseVia = (clase: string | null | undefined) => (clase ? CLASE_VIA_ES[clase.toLowerCase()] ?? clase : null);
const factorTexto = (factor: number) => (factor / 1000).toLocaleString("es-BO", { maximumFractionDigits: 2 });
const tipoRestriccion = (r: RestriccionPaleta) => (r.tipo === "Bloqueo" ? "Bloqueo" : r.factor !== null ? `Penalización ×${factorTexto(r.factor)}` : "Penalización");

export function PaletaComandos({
  abierta, onCerrar, incidentes, ordenes, acciones, onAbrirIncidente, onAbrirOrden, onIrA,
  restricciones = [], onVerRestriccion, buscarCalles, onVerCalle, servicios = [], cuadrillas = [], onVerCuadrilla, capas = [], onAlternarCapa,
}: {
  abierta: boolean;
  onCerrar: () => void;
  incidentes: IncidenteEquipo[];
  ordenes: OrdenEquipo[] | null;
  acciones: AccionPaleta[];
  onAbrirIncidente: (id: string) => void;
  onAbrirOrden: (id: string) => void;
  onIrA: (lugar: { lat: number; lon: number; etiqueta: string }) => void;
  restricciones?: RestriccionPaleta[];
  onVerRestriccion?: (restriccion: RestriccionPaleta) => void;
  /** C2 street search; without it the «Calles» group is not offered. */
  buscarCalles?: (consulta: string, signal: AbortSignal) => Promise<CallePaleta[]>;
  onVerCalle?: (calle: CallePaleta) => void;
  servicios?: ServicioPaleta[];
  cuadrillas?: CuadrillaPaleta[];
  onVerCuadrilla?: (cuadrilla: CuadrillaPaleta) => void;
  capas?: CapaPaleta[];
  onAlternarCapa?: (id: string) => void;
}) {
  const dialogo = useRef<HTMLDialogElement>(null);
  const entrada = useRef<HTMLInputElement>(null);
  const abridor = useRef<HTMLElement | null>(null);
  const prefijo = useId();
  const [consulta, setConsulta] = useState("");
  const [activo, setActivo] = useState(0);
  const [lugares, setLugares] = useState<Lugares>({ estado: "inactivo" });
  const [calles, setCalles] = useState<Busqueda<CallePaleta>>({ estado: "inactivo" });
  const buscarCallesRef = useRef(buscarCalles);
  buscarCallesRef.current = buscarCalles;
  const conCalles = Boolean(buscarCalles);

  useEffect(() => {
    const d = dialogo.current;
    if (!d) return;
    if (abierta && !d.open) {
      abridor.current = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      setConsulta("");
      setActivo(0);
      setLugares({ estado: "inactivo" });
      setCalles({ estado: "inactivo" });
      d.showModal();
      entrada.current?.focus();
    } else if (!abierta && d.open) {
      d.close();
      abridor.current?.focus();
      abridor.current = null;
    }
  }, [abierta]);

  const texto = consulta.trim();
  useEffect(() => {
    if (!abierta || texto.length < ADDRESS_SEARCH_MIN_LENGTH) {
      setLugares({ estado: "inactivo" });
      return;
    }
    const control = new AbortController();
    setLugares({ estado: "buscando" });
    const espera = window.setTimeout(() => {
      searchAddresses(texto, control.signal)
        .then((items) => { if (!control.signal.aborted) setLugares({ estado: "listo", items }); })
        .catch(() => { if (!control.signal.aborted) setLugares({ estado: "error" }); });
    }, PALETA_DEBOUNCE_MS);
    return () => { window.clearTimeout(espera); control.abort(); };
  }, [abierta, texto]);

  useEffect(() => {
    if (!abierta || !conCalles || texto.length < PALETA_CALLES_MIN) {
      setCalles({ estado: "inactivo" });
      return;
    }
    const control = new AbortController();
    setCalles({ estado: "buscando" });
    const espera = window.setTimeout(() => {
      const buscar = buscarCallesRef.current;
      if (!buscar) return;
      buscar(texto, control.signal)
        .then((items) => { if (!control.signal.aborted) setCalles({ estado: "listo", items }); })
        .catch(() => { if (!control.signal.aborted) setCalles({ estado: "error" }); });
    }, PALETA_DEBOUNCE_MS);
    return () => { window.clearTimeout(espera); control.abort(); };
  }, [abierta, texto, conCalles]);

  const tokens = useMemo(() => normalizar(texto).split(/\s+/).filter(Boolean), [texto]);
  const grupos = useMemo<Grupo[]>(() => {
    const conConsulta = tokens.length > 0;
    const filtrar = <T,>(items: T[], ...campos: Array<(item: T) => string | null | undefined>) =>
      items.filter((item) => coincide(tokens, ...campos.map((c) => c(item)))).slice(0, MAX_POR_GRUPO);
    const deAcciones = acciones
      .filter((a) => coincide(tokens, a.etiqueta))
      .map((a): Resultado => ({ clave: `accion-${a.id}`, etiqueta: a.etiqueta, atajo: a.atajo, ejecutar: a.ejecutar }));
    const reporte = (i: IncidenteEquipo): Resultado => {
      const lugar = textoLugar(i.calle, i.barrio);
      return {
        clave: `incidente-${i.id}`,
        etiqueta: `${i.codigoSeguimiento} · ${i.tipo ?? "Sin tipo"}${lugar ? ` · ${lugar}` : ""}`,
        detalle: i.estado,
        ejecutar: () => onAbrirIncidente(i.id),
      };
    };
    // The state too, so «rechazado» or «resuelto» browse the other reports (T58).
    const camposIncidente = [
      (i: IncidenteEquipo) => i.codigoSeguimiento, (i: IncidenteEquipo) => i.tipo, (i: IncidenteEquipo) => i.categoria,
      (i: IncidenteEquipo) => i.calle, (i: IncidenteEquipo) => i.barrio,
      (i: IncidenteEquipo) => i.descripcion, (i: IncidenteEquipo) => i.estado,
    ];
    const pendientes = filtrar(incidentes.filter((i) => i.estado === "Pendiente"), ...camposIncidente).map(reporte);
    const otros = conConsulta ? filtrar(incidentes.filter((i) => i.estado !== "Pendiente"), ...camposIncidente).map(reporte) : [];
    const deRestricciones = filtrar(restricciones, (r) => r.nombre, (r) => `tramo ${r.idTramo}`, tipoRestriccion).map((r): Resultado => ({
      clave: `restriccion-${r.idTramo}`,
      etiqueta: `${r.nombre?.trim() || `Tramo ${r.idTramo}`} · ${tipoRestriccion(r)}`,
      detalle: r.hasta ? `hasta las ${horaLaPaz(new Date(r.hasta))}` : "sin fin",
      ejecutar: () => onVerRestriccion?.(r),
    }));
    const deCalles = conConsulta && calles.estado === "listo"
      ? calles.items.slice(0, MAX_POR_GRUPO).map((c): Resultado => ({
        clave: `calle-${c.idTramo}`,
        etiqueta: textoLugar(c.nombre, c.barrio) ?? c.nombre,
        detalle: [textoClaseVia(c.clase), typeof c.distanciaM === "number" ? `a ${Math.round(c.distanciaM)} m` : null].filter(Boolean).join(" · ") || undefined,
        ejecutar: () => onVerCalle?.(c),
      }))
      : [];
    const deLugares = conConsulta && lugares.estado === "listo"
      ? lugares.items.map((l): Resultado => ({ clave: `lugar-${l.id}`, etiqueta: l.label, ejecutar: () => onIrA({ lat: l.lat, lon: l.lon, etiqueta: l.label }) }))
      : [];
    const deServicios = conConsulta
      ? filtrar(servicios, (v) => v.nombre, (v) => v.tipo).map((v): Resultado => ({ clave: `servicio-${v.id}`, etiqueta: v.nombre, detalle: v.tipo, ejecutar: () => onIrA({ lat: v.lat, lon: v.lon, etiqueta: v.nombre }) }))
      : [];
    const deCuadrillas = filtrar(cuadrillas, (c) => c.codigo ?? null, (c) => nombreCuadrilla(c.nombre), (c) => (c.estado ? ESTADO_CUADRILLA[c.estado] ?? c.estado : null)).map((c): Resultado => ({
      clave: `cuadrilla-${c.idCuenta}`,
      etiqueta: c.codigo ? `${c.codigo} · ${nombreCuadrilla(c.nombre)}` : nombreCuadrilla(c.nombre),
      detalle: c.estado ? ESTADO_CUADRILLA[c.estado] ?? c.estado : undefined,
      ejecutar: () => onVerCuadrilla?.(c),
    }));
    const deOrdenes = conConsulta
      ? (ordenes ?? [])
        .filter((o) => coincide(tokens, o.incidente?.codigoSeguimiento, o.cuadrilla ? nombreCuadrilla(o.cuadrilla.nombre) : null, o.tipo))
        .slice(0, MAX_POR_GRUPO)
        .map((o): Resultado => ({
          clave: `orden-${o.id}`,
          etiqueta: `Orden ${o.incidente?.codigoSeguimiento ?? "sin incidente"} · ${o.cuadrilla ? nombreCuadrilla(o.cuadrilla.nombre) : "Sin cuadrilla"}`,
          detalle: o.estado,
          ejecutar: () => onAbrirOrden(o.id),
        }))
      : [];
    const deCapas = capas
      .map((c) => ({ c, etiqueta: `${c.visible ? "Ocultar" : "Mostrar"} capa: ${c.etiqueta}` }))
      .filter(({ etiqueta }) => coincide(tokens, etiqueta))
      .map(({ c, etiqueta }): Resultado => ({ clave: `capa-${c.id}`, etiqueta, ejecutar: () => onAlternarCapa?.(c.id) }));
    return [
      { nombre: "Acciones", items: deAcciones },
      { nombre: "Reportes pendientes", items: pendientes },
      { nombre: "Otros reportes", items: otros },
      { nombre: "Restricciones vigentes", items: deRestricciones },
      { nombre: "Calles", items: deCalles },
      { nombre: "Barrios", items: deLugares },
      { nombre: "Servicios", items: deServicios },
      { nombre: "Cuadrillas", items: deCuadrillas },
      { nombre: "Órdenes", items: deOrdenes },
      { nombre: "Capas", items: deCapas },
    ].filter((g) => g.items.length > 0);
  }, [tokens, acciones, incidentes, restricciones, calles, lugares, servicios, cuadrillas, ordenes, capas, onAbrirIncidente, onAbrirOrden, onIrA, onVerRestriccion, onVerCalle, onVerCuadrilla, onAlternarCapa]);

  const planos = grupos.flatMap((g) => g.items);
  const indiceActivo = planos.length ? Math.min(activo, planos.length - 1) : -1;
  const idOpcion = (i: number) => `${prefijo}-opcion-${i}`;

  const ejecutar = (r: Resultado | undefined) => {
    if (!r) return;
    r.ejecutar();
    onCerrar();
  };
  const cerrar = (e: SyntheticEvent) => { e.preventDefault(); e.stopPropagation(); onCerrar(); };
  const alPresionar = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === "ArrowDown") { e.preventDefault(); setActivo(Math.min(planos.length - 1, indiceActivo + 1)); }
    else if (e.key === "ArrowUp") { e.preventDefault(); setActivo(Math.max(0, indiceActivo - 1)); }
    else if (e.key === "Enter") { e.preventDefault(); ejecutar(planos[indiceActivo]); }
    else if (e.key === "Escape") cerrar(e);
  };

  let posicion = 0;
  return (
    <dialog ref={dialogo} aria-label="Paleta de comandos" onCancel={cerrar}
      onClick={(e) => { if (e.target === e.currentTarget) onCerrar(); }}
      className="mt-[110px] w-[620px] max-w-[calc(100vw-32px)] overflow-hidden rounded-[14px] border border-[var(--a-borde-fuerte)] bg-[var(--a-panel)] p-0 text-[var(--a-texto)] shadow-[var(--a-sombra)] backdrop:bg-[rgba(4,6,9,0.6)]">
      <div className="flex items-center gap-2.5 border-b border-[var(--a-borde)] px-4">
        <label htmlFor={`${prefijo}-q`} className="whitespace-nowrap text-xs text-[var(--a-tenue)]">Buscar o ejecutar</label>
        <input ref={entrada} id={`${prefijo}-q`} type="text" role="combobox" aria-expanded="true" aria-controls={`${prefijo}-lista`} aria-autocomplete="list"
          aria-activedescendant={indiceActivo >= 0 ? idOpcion(indiceActivo) : undefined} autoComplete="off"
          placeholder="Código AC-…, avenida, barrio, cuadrilla, capa o acción"
          value={consulta} onChange={(e) => { setConsulta(e.target.value); setActivo(0); }} onKeyDown={alPresionar}
          className="h-[54px] flex-1 border-0 bg-transparent text-base text-[var(--a-texto)] outline-none placeholder:text-[var(--a-debil)]" />
      </div>
      <div id={`${prefijo}-lista`} role="listbox" aria-label="Resultados" className="max-h-[420px] overflow-auto p-1.5">
        {grupos.map((g) => (
          <div key={g.nombre} role="group" aria-label={g.nombre}>
            <div role="presentation" className="px-2.5 pb-1 pt-2.5 text-[11.5px] text-[var(--a-debil)]">{g.nombre}</div>
            {g.items.map((r) => {
              const i = posicion++;
              return (
                <div key={r.clave} id={idOpcion(i)} role="option" aria-selected={i === indiceActivo} aria-label={r.detalle ? `${r.etiqueta}, ${r.detalle}` : r.etiqueta}
                  onMouseMove={() => { if (i !== indiceActivo) setActivo(i); }} onClick={() => ejecutar(r)}
                  className={`flex cursor-pointer items-center gap-2.5 rounded-lg px-2.5 py-2 text-[13.5px] ${i === indiceActivo ? "bg-[var(--a-acento)]/15 shadow-[inset_2px_0_0_var(--a-acento)]" : ""}`}>
                  <span>{resaltar(r.etiqueta, tokens)}</span>
                  {(r.detalle || r.atajo) && (
                    <small className="ml-auto text-right text-xs text-[var(--a-tenue)]">
                      {r.detalle && resaltar(r.detalle, tokens)}
                      {r.atajo && <kbd className="ml-1 rounded border border-[var(--a-borde-fuerte)] bg-[var(--a-hover)] px-1.5 py-0.5 font-mono text-[11px] font-semibold">{r.atajo}</kbd>}
                    </small>
                  )}
                </div>
              );
            })}
          </div>
        ))}
        {!planos.length && lugares.estado !== "buscando" && calles.estado !== "buscando" && texto && (
          <p className="m-0 px-4 py-5 text-[13px] text-[var(--a-tenue)]">Sin resultados para «{texto}». Probá con un código (AC-…), una avenida, un barrio, una cuadrilla o el nombre de una capa.</p>
        )}
      </div>
      <div className="flex justify-between border-t border-[var(--a-borde)] px-3.5 py-2 text-[11.5px] text-[var(--a-debil)]">
        <span role="status">
          {lugares.estado === "buscando" ? "Buscando lugares…"
            : calles.estado === "buscando" ? "Buscando calles…"
              : lugares.estado === "error" ? "No pudimos buscar lugares ahora."
                : calles.estado === "error" ? "No pudimos buscar calles ahora."
                  : `${planos.length} resultado${planos.length === 1 ? "" : "s"}`}
        </span>
        <span>↑ ↓ moverse · Enter ejecutar · Esc cerrar</span>
      </div>
    </dialog>
  );
}
