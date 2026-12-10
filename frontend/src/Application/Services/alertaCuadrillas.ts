import { alertaFetch, problem } from "./alertaAuth";
import { ApiError } from "./alertaEquipo";

/**
 * Crew orders from the Sala de situación (plan Etapa 7, T23): create an order from a validated incident whose type has
 * the «Genera orden de cuadrilla» switch on (T74), list,
 * read, cancel and reassign. Validador or Administrador only. Contracts: `backend/docs/cuadrillas.md`.
 */

/** `GET /api/cuadrillas/cuentas`: an active account with the Cuadrilla role; no email or other personal data. */
export interface CuadrillaDisponible { idCuenta: string; nombre: string | null; ordenesAbiertas: number; codigo?: string | null }
/** The incident of an order, as the API sends it. */
export interface IncidenteDeOrden {
  id: string;
  codigoSeguimiento: string;
  idTipo: number;
  tipo: string | null;
  categoria: string | null;
  estado: string;
  lat: number;
  lon: number;
  descripcion: string | null;
  tieneFoto: boolean;
  fotoUrl: string | null;
  vigenteHasta: string | null;
}
export interface EjecucionOrden {
  id: string;
  idOrden: string;
  resultado: string;
  observacion: string | null;
  lat: number | null;
  lon: number | null;
  fechaDispositivo: string;
  fechaRecepcion: string;
  tieneFoto: boolean;
  fotoUrl: string | null;
}
/** An order for the team. `cuadrilla` is null after the crew account was deleted; `incidente` null for a preventive order. */
export interface OrdenEquipo {
  id: string;
  tipo: string;
  estado: string;
  prioridad: string;
  indicaciones: string | null;
  fechaAsignacion: string;
  fechaCierre: string | null;
  ultimoResultado: string | null;
  incidente: IncidenteDeOrden | null;
  cuadrilla: { id: string; nombre: string | null } | null;
}
export interface OrdenConEjecuciones extends OrdenEquipo { ejecuciones: EjecucionOrden[] }
export interface PaginaOrdenes { items: OrdenEquipo[]; total: number; page: number; pageSize: number }
export interface FiltroOrdenes { estados: string[]; cuenta?: string | null; desde?: string; hasta?: string; page?: number; pageSize?: number }
export interface SolicitudOrden { idIncidente: string; idCuenta: string; prioridad: string; indicaciones?: string }

export const ESTADOS_ORDEN = ["Asignada", "Observada", "Completada", "Cancelada"] as const;
export const ESTADOS_ORDEN_ABIERTA = ["Asignada", "Observada"];
export const PRIORIDADES_ORDEN = ["Alta", "Media", "Baja"] as const;
export const MAX_INDICACIONES = 500;
export const ORDENES_PAGE_SIZE = 20;
/** Page size used to load every open order for the map (the API maximum). */
export const ORDENES_MAPA_PAGE_SIZE = 200;

/**
 * T74 / S34: a type generates crew orders when its «Genera orden de cuadrilla» switch (`generaOrdenCuadrilla` of
 * `GET /api/public/tipos-incidente`, set in Administración) is on. Without the field (older API) no order is offered.
 */
export const generaOrden = (tipo: { generaOrdenCuadrilla?: boolean } | null | undefined) => tipo?.generaOrdenCuadrilla === true;
export const nombreCuadrilla = (nombre: string | null | undefined) => nombre?.trim() || "Cuadrilla sin nombre";
export const RESULTADO_TEXTO: Record<string, string> = { Resuelto: "Resuelto", NoResuelto: "No resuelto", Observado: "Observado" };

async function leer<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await alertaFetch(path, init);
  if (!response.ok) throw new ApiError((await problem(response)).message, response.status);
  return ((await response.json()) as { data: T }).data;
}
const post = <T>(path: string, body: unknown) => leer<T>(path, { method: "POST", body: JSON.stringify(body) });
const orden = (id: string) => `/api/cuadrillas/ordenes/${encodeURIComponent(id)}`;

export async function listarCuadrillas(): Promise<CuadrillaDisponible[]> {
  return (await leer<{ items: CuadrillaDisponible[] }>("/api/cuadrillas/cuentas")).items ?? [];
}

export function crearOrden(solicitud: SolicitudOrden): Promise<OrdenEquipo> {
  return post<OrdenEquipo>("/api/cuadrillas/ordenes", solicitud);
}

export function listarOrdenes(filtro: FiltroOrdenes): Promise<PaginaOrdenes> {
  const params = new URLSearchParams();
  if (filtro.estados.length > 0) params.set("estado", filtro.estados.join(","));
  if (filtro.cuenta) params.set("cuenta", filtro.cuenta);
  if (filtro.desde) params.set("desde", filtro.desde);
  if (filtro.hasta) params.set("hasta", filtro.hasta);
  params.set("page", String(filtro.page ?? 1));
  params.set("pageSize", String(filtro.pageSize ?? ORDENES_PAGE_SIZE));
  return leer<PaginaOrdenes>(`/api/cuadrillas/ordenes?${params}`);
}

/** Every open order (Asignada, Observada), page by page: the map draws them all. */
export async function listarOrdenesAbiertas(pageSize = ORDENES_MAPA_PAGE_SIZE): Promise<OrdenEquipo[]> {
  const todas: OrdenEquipo[] = [];
  for (let page = 1; ; page++) {
    const pagina = await listarOrdenes({ estados: ESTADOS_ORDEN_ABIERTA, page, pageSize });
    todas.push(...pagina.items);
    if (pagina.items.length === 0 || todas.length >= pagina.total) return todas;
  }
}

export const obtenerOrden = (id: string) => leer<OrdenConEjecuciones>(orden(id));
export const cancelarOrden = (id: string, motivo?: string) => post<OrdenEquipo>(`${orden(id)}/cancelar`, motivo ? { motivo } : {});
export const reasignarOrden = (id: string, idCuenta: string) => post<OrdenEquipo>(`${orden(id)}/reasignar`, { idCuenta });

/**
 * A crew on shift (S30 C7, D1; `backend/docs/cuadrillas-posicion.md`): its last GPS point only, as the API gives it.
 * `estado`: EnRuta (recent point and an open order), EnTurno (recent point), SinConexion (last point older than 120 s).
 */
export type EstadoCuadrillaTurno = "EnRuta" | "EnTurno" | "SinConexion";
export interface CuadrillaEnTurno {
  idCuenta: string;
  nombre: string | null;
  lat: number;
  lon: number;
  ultimaPosicionEn: string;
  ejecucionesEnCola: number;
  estado: EstadoCuadrillaTurno;
  ordenesAbiertas: number;
  idOrdenEnCurso?: string | null;
  codigo?: string | null;
}

/** A crew whose last point is older than this is «Sin conexión» (C7: 120 s exactly is still online). */
export const SIN_CONEXION_MS = 120_000;

/** `GET /api/cuadrillas/en-turno` (Validador or Administrador). */
export async function listarCuadrillasEnTurno(): Promise<CuadrillaEnTurno[]> {
  return (await leer<{ items: CuadrillaEnTurno[] }>("/api/cuadrillas/en-turno")).items ?? [];
}

/** The state now: the API's state, turned into SinConexion once the last point is older than 120 s (no new event comes). */
export function estadoCuadrillaAhora(c: Pick<CuadrillaEnTurno, "estado" | "ultimaPosicionEn">, ahora: Date): EstadoCuadrillaTurno {
  if (c.estado === "SinConexion") return "SinConexion";
  const edad = ahora.getTime() - Date.parse(c.ultimaPosicionEn);
  return Number.isFinite(edad) && edad > SIN_CONEXION_MS ? "SinConexion" : c.estado;
}

/** Santa Cruz is UTC−4 all year (no daylight saving time). */
const ZONA_SANTA_CRUZ = "-04:00";

/**
 * Date inputs (`YYYY-MM-DD`, Santa Cruz days) to the API range of `FechaAsignacion`: `desde` from the start of its day
 * (included) and `hasta` up to the start of the next day (excluded), so the chosen last day counts whole.
 */
export function rangoFechas(desde: string, hasta: string): { desde?: string; hasta?: string } {
  const inicio = (dia: string) => `${dia}T00:00:00${ZONA_SANTA_CRUZ}`;
  let fin: string | undefined;
  if (hasta) {
    const siguiente = new Date(`${hasta}T00:00:00Z`);
    siguiente.setUTCDate(siguiente.getUTCDate() + 1);
    fin = inicio(siguiente.toISOString().slice(0, 10));
  }
  return { desde: desde ? inicio(desde) : undefined, hasta: fin };
}
