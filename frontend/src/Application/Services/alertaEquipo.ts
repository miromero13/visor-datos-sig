import type { Derivacion } from "./alertaPublic";
import { alertaFetch, problem } from "./alertaAuth";

/** Team API of the Sala de situación (PT-21). See `backend/docs/incidentes.md`. Never includes the reporting account. */

export interface IncidenteEquipo {
  id: string;
  codigoSeguimiento: string;
  idTipo: number;
  tipo: string | null;
  categoria: string | null;
  restriccionRuteo: string | null;
  estado: string;
  lat: number;
  lon: number;
  descripcion: string | null;
  origen: string;
  tieneFoto: boolean;
  fotoUrl: string | null;
  fechaReporte: string;
  fechaValidacion: string | null;
  vigenteHasta: string | null;
  derivadoA: Derivacion | null;
  fechaDerivacion: string | null;
  ultimaEvidenciaEn: string | null;
  idIncidenteFusion: string | null;
  fechaCierre: string | null;
  /** Street and neighbourhood of the report (T64c, optional until every API sends them; never invented). */
  calle?: string | null;
  barrio?: string | null;
}
export interface SugerenciaFusion { id: string; codigoSeguimiento: string; distanciaM: number; fechaReporte: string }
export interface RestriccionIncidente { idRestriccion: number; idTramo: number; idInstantanea: number; tipo: string; factor: number | null; desde: string; hasta: string | null; activa: boolean }
/**
 * Segment metadata the API adds to each feature (T62, `backend/docs/ruteo.md` «Metadatos de tramo»); `barrio` comes with
 * T64c. All optional: an older API sends only `idTramo`.
 */
export interface PropiedadesTramo {
  idTramo: number;
  nombre?: string | null;
  clase?: string | null;
  longitudM?: number | null;
  indiceSusceptibilidad?: number | null;
  nivelSusceptibilidad?: "alta" | "media" | "baja" | null;
  barrio?: string | null;
}
/** GeoJSON of segments of the loaded graph (`GET /api/tramos`, `tramosSugeridosGeometria`): one LineString per IdTramo. */
export type TramosGeoJson = GeoJSON.FeatureCollection<GeoJSON.LineString, PropiedadesTramo>;
/** `GET /api/tramos?ids=`: the requested segments that exist, in order, plus the ids the loaded snapshot does not have. */
export type TramosConsulta = TramosGeoJson & { desconocidos: number[] };
/** Restriction a validation creates on the routing graph (C1). */
export type TipoRestriccion = "Bloqueo" | "Penalizacion";
/**
 * `tipoRestriccionSugerido` and `factorPenalizacion` (C1) are optional so the Sala keeps working against an API that
 * does not send them yet: the type then comes from `incidente.restriccionRuteo`.
 */
export interface DetalleIncidente {
  incidente: IncidenteEquipo;
  tramosSugeridos: number[];
  tramosSugeridosGeometria: TramosGeoJson;
  sugerenciaFusion: SugerenciaFusion | null;
  restricciones: RestriccionIncidente[];
  tipoRestriccionSugerido?: TipoRestriccion | null;
  factorPenalizacion?: number | null;
}
export interface Bandeja { items: IncidenteEquipo[]; total: number; page: number; pageSize: number; restriccionesSinRemapear: number | null }
/**
 * `orden: "prioridad"` (D8, API 7177396) orders pending reports by type priority, then oldest first; the API accepts it
 * only for `Pendiente` and answers 400 otherwise (or when it does not know it yet).
 */
export interface FiltroBandeja { estados: string[]; categoria?: string | null; idTipo?: number | null; page?: number; pageSize?: number; orden?: "prioridad" }
/** `GET /api/entidades/activas`: only active entities and what the public label shows. */
export interface EntidadActiva { idEntidad: number; nombre: string; canalOficialUrl: string | null; canalOficialTexto: string | null; verificado: boolean }
/** Incident summary of `GET /api/restricciones/sin-remapear`. */
export interface IncidenteDeRestriccion { id: string; codigoSeguimiento: string; estado: string; tipo: string | null; lat: number; lon: number }
export interface RestriccionSinRemapear { idRestriccion: number; idTramo: number; idInstantanea: number; tipo: string; factor: number | null; desde: string; hasta: string | null; incidente: IncidenteDeRestriccion | null }
/** `geometria` comes only with `?geometria=1`; null when the loaded graph has no such segment. */
export interface RestriccionVigente { idTramo: number; tipo: string; factor: number | null; desde: string; hasta: string | null; geometria?: GeoJSON.LineString | null }
export type SolicitudRevalidacion = { accion: "remapear"; tramos: number[] } | { accion: "expirar" };
export interface ResultadoRevalidacion { restriccion: RestriccionIncidente; nuevas: RestriccionIncidente[] }
/** Absent `tipoRestriccion` keeps the type of the incident type (C1). */
export interface SolicitudValidacion { idTipo?: number; vigenciaHoras?: number; hastaResolver?: boolean; tramos?: number[]; tipoRestriccion?: TipoRestriccion }
/** Segment found by street name (C2, `GET /api/tramos/buscar`). */
export interface TramoBuscado {
  idTramo: number;
  nombre: string;
  clase: string;
  longitudM: number;
  distanciaM?: number | null;
  geometria: GeoJSON.LineString;
  nivelSusceptibilidad?: "alta" | "media" | "baja" | null;
  indiceSusceptibilidad?: number | null;
  barrio?: string | null;
}
/** Incident summary of a duplicate pair (C3); only the fields the inbox shows are relied on. */
export interface IncidenteResumenDuplicado { id: string; codigoSeguimiento: string; tipo?: string | null; idTipo?: number; estado?: string; lat?: number; lon?: number; fechaReporte?: string; calle?: string | null; barrio?: string | null }

const parte = (valor: unknown) => (typeof valor === "string" && valor.trim() ? valor.trim() : null);
/** «calle · barrio» from what the API sent, omitting the missing part; null when it sent neither (never invented). */
export function textoLugar(calle: unknown, barrio: unknown): string | null {
  return [parte(calle), parte(barrio)].filter(Boolean).join(" · ") || null;
}
/** Pending pair within 400 m and 60 min (C3), the same rule as the fusion suggestion of the detail. */
export interface ParDuplicado { a: IncidenteResumenDuplicado; b: IncidenteResumenDuplicado; distanciaM: number; minutosDiferencia: number }

/** Error with the HTTP status, so the panel can tell a refusal (403) from other failures. */
export class ApiError extends Error {
  constructor(message: string, readonly status: number) { super(message); }
}

/** Team request with the session (renewed once on 401); the `data` of the envelope, or an `ApiError` with the API `detail`. */
export async function leer<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await alertaFetch(path, init);
  if (!response.ok) throw new ApiError((await problem(response)).message, response.status);
  return ((await response.json()) as { data: T }).data;
}

/** `keepalive` lets a delayed send (D2) leave while the page is being hidden or closed. */
export interface OpcionesEnvio { keepalive?: boolean }
const post = <T>(path: string, body: unknown, opciones: OpcionesEnvio = {}) =>
  leer<T>(path, opciones.keepalive ? { method: "POST", body: JSON.stringify(body), keepalive: true } : { method: "POST", body: JSON.stringify(body) });

export function listarBandeja(filtro: FiltroBandeja): Promise<Bandeja> {
  const params = new URLSearchParams({ estado: filtro.estados.join(",") });
  if (filtro.categoria) params.set("categoria", filtro.categoria);
  if (filtro.idTipo) params.set("idTipo", String(filtro.idTipo));
  if (filtro.orden) params.set("orden", filtro.orden);
  params.set("page", String(filtro.page ?? 1));
  params.set("pageSize", String(filtro.pageSize ?? 50));
  return leer<Bandeja>(`/api/incidentes?${params}`);
}

const sinTramos = (): TramosGeoJson => ({ type: "FeatureCollection", features: [] });

export async function obtenerDetalle(id: string): Promise<DetalleIncidente> {
  const detalle = await leer<DetalleIncidente>(`/api/incidentes/${encodeURIComponent(id)}`);
  return { ...detalle, tramosSugeridosGeometria: detalle.tramosSugeridosGeometria ?? sinTramos() };
}

/** The private photo (team only); it is never a public URL. */
export async function obtenerFoto(fotoUrl: string): Promise<Blob> {
  const response = await alertaFetch(fotoUrl);
  if (!response.ok) throw new ApiError((await problem(response, "No pudimos cargar la foto.")).message, response.status);
  return response.blob();
}

type Resultado = { incidente: IncidenteEquipo; restricciones: RestriccionIncidente[] };
const accion = (id: string, nombre: string) => `/api/incidentes/${encodeURIComponent(id)}/${nombre}`;
export const validar = (id: string, solicitud: SolicitudValidacion, opciones?: OpcionesEnvio) => post<Resultado>(accion(id, "validar"), solicitud, opciones);
export const derivar = (id: string, idEntidad: number) => post<Resultado>(accion(id, "derivar"), { idEntidad });
export const rechazar = (id: string, motivo?: string, opciones?: OpcionesEnvio) => post<Resultado>(accion(id, "rechazar"), motivo ? { motivo } : {}, opciones);
export const fusionar = (id: string, idIncidenteDestino: string, opciones?: OpcionesEnvio) => post<Resultado>(accion(id, "fusionar"), { idIncidenteDestino }, opciones);
export const resolver = (id: string) => post<Resultado>(accion(id, "resolver"), {});

/** Active entities to derive to (Validador or Administrador; 403 for anyone else). */
export async function listarEntidadesActivas(): Promise<EntidadActiva[]> {
  return (await leer<{ items: EntidadActiva[] }>("/api/entidades/activas")).items ?? [];
}

export async function restriccionesSinRemapear(): Promise<RestriccionSinRemapear[]> {
  return (await leer<{ restricciones: RestriccionSinRemapear[] }>("/api/restricciones/sin-remapear")).restricciones;
}

/** Active restrictions of the loaded snapshot, each with the LineString of its segment. */
export async function restriccionesVigentes(): Promise<RestriccionVigente[]> {
  return (await leer<{ restricciones: RestriccionVigente[] }>("/api/restricciones/vigentes?geometria=1")).restricciones;
}

/** Default of `Ruteo__MaxTramosPorConsulta`: ids per `GET /api/tramos` call. */
export const TRAMOS_MAX_POR_CONSULTA = 200;

/** Geometry of segments of the loaded graph by id, in batches of the API maximum; `desconocidos` = ids it does not have. */
export async function obtenerTramos(ids: number[]): Promise<TramosConsulta> {
  const unicos = [...new Set(ids)];
  const resultado: TramosConsulta = { type: "FeatureCollection", features: [], desconocidos: [] };
  for (let i = 0; i < unicos.length; i += TRAMOS_MAX_POR_CONSULTA) {
    const lote = unicos.slice(i, i + TRAMOS_MAX_POR_CONSULTA);
    const parte = await leer<TramosConsulta>(`/api/tramos?${new URLSearchParams({ ids: lote.join(",") })}`);
    resultado.features.push(...(parte.features ?? []));
    resultado.desconocidos.push(...(parte.desconocidos ?? []));
  }
  return resultado;
}

/** Shortest query and default/maximum results of `GET /api/tramos/buscar` (C2). */
export const TRAMOS_BUSQUEDA_MINIMO = 2;
export const TRAMOS_BUSQUEDA_LIMITE = 8;
const TRAMOS_BUSQUEDA_MAXIMO = 20;

/**
 * Segments of the loaded graph whose street name has every word of `q` (accent-insensitive, C2), nearest to `lat`/`lon`
 * first. Under 2 characters it does not call the API; 503 (no published graph) comes back as an `ApiError`.
 */
export async function buscarTramos(
  { q, lat, lon, limite = TRAMOS_BUSQUEDA_LIMITE }: { q: string; lat?: number; lon?: number; limite?: number },
  signal?: AbortSignal,
): Promise<TramoBuscado[]> {
  const texto = q.trim().replace(/\s+/g, " ");
  if (texto.length < TRAMOS_BUSQUEDA_MINIMO) return [];
  const params = new URLSearchParams({ q: texto });
  if (lat !== undefined && lon !== undefined) {
    params.set("lat", String(lat));
    params.set("lon", String(lon));
  }
  params.set("limite", String(Math.min(TRAMOS_BUSQUEDA_MAXIMO, Math.max(1, Math.round(limite)))));
  return (await leer<{ items: TramoBuscado[] }>(`/api/tramos/buscar?${params}`, signal ? { signal } : undefined)).items ?? [];
}

/** Suggested duplicate pairs among pending reports (C3; Validador or Administrador). */
export async function listarDuplicados(): Promise<ParDuplicado[]> {
  return (await leer<{ items: ParDuplicado[] }>("/api/incidentes/duplicados")).items ?? [];
}

/** Re-validate a restriction the reload could not re-map: move it to segments of the loaded graph or expire it. */
export const revalidarRestriccion = (idRestriccion: number, solicitud: SolicitudRevalidacion) =>
  post<ResultadoRevalidacion>(`/api/restricciones/${encodeURIComponent(String(idRestriccion))}/revalidar`, solicitud);

/** States the Sala de situación offers as filters, in the order of the state machine. */
export const ESTADOS_INCIDENTE = ["Pendiente", "Validado", "Derivado", "Resuelto", "Expirado", "Rechazado", "Fusionado"] as const;
/** States drawn on the Sala map: waiting for review or published. */
export const ESTADOS_ACTIVOS = ["Pendiente", "Validado", "Derivado"];
export const ROLES_REVISORES = ["Validador", "Administrador"];
export const ROLES_EQUIPO = ["Validador", "Cuadrilla", "Administrador"];
