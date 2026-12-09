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
}
export interface SugerenciaFusion { id: string; codigoSeguimiento: string; distanciaM: number; fechaReporte: string }
export interface RestriccionIncidente { idRestriccion: number; idTramo: number; idInstantanea: number; tipo: string; factor: number | null; desde: string; hasta: string | null; activa: boolean }
/** GeoJSON of segments of the loaded graph (`GET /api/tramos`, `tramosSugeridosGeometria`): one LineString per IdTramo. */
export type TramosGeoJson = GeoJSON.FeatureCollection<GeoJSON.LineString, { idTramo: number }>;
/** `GET /api/tramos?ids=`: the requested segments that exist, in order, plus the ids the loaded snapshot does not have. */
export type TramosConsulta = TramosGeoJson & { desconocidos: number[] };
export interface DetalleIncidente { incidente: IncidenteEquipo; tramosSugeridos: number[]; tramosSugeridosGeometria: TramosGeoJson; sugerenciaFusion: SugerenciaFusion | null; restricciones: RestriccionIncidente[] }
export interface Bandeja { items: IncidenteEquipo[]; total: number; page: number; pageSize: number; restriccionesSinRemapear: number | null }
export interface FiltroBandeja { estados: string[]; categoria?: string | null; idTipo?: number | null; page?: number; pageSize?: number }
/** `GET /api/entidades/activas`: only active entities and what the public label shows. */
export interface EntidadActiva { idEntidad: number; nombre: string; canalOficialUrl: string | null; canalOficialTexto: string | null; verificado: boolean }
/** Incident summary of `GET /api/restricciones/sin-remapear`. */
export interface IncidenteDeRestriccion { id: string; codigoSeguimiento: string; estado: string; tipo: string | null; lat: number; lon: number }
export interface RestriccionSinRemapear { idRestriccion: number; idTramo: number; idInstantanea: number; tipo: string; factor: number | null; desde: string; hasta: string | null; incidente: IncidenteDeRestriccion | null }
/** `geometria` comes only with `?geometria=1`; null when the loaded graph has no such segment. */
export interface RestriccionVigente { idTramo: number; tipo: string; factor: number | null; desde: string; hasta: string | null; geometria?: GeoJSON.LineString | null }
export type SolicitudRevalidacion = { accion: "remapear"; tramos: number[] } | { accion: "expirar" };
export interface ResultadoRevalidacion { restriccion: RestriccionIncidente; nuevas: RestriccionIncidente[] }
export interface SolicitudValidacion { idTipo?: number; vigenciaHoras?: number; hastaResolver?: boolean; tramos?: number[] }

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

const post = <T>(path: string, body: unknown) => leer<T>(path, { method: "POST", body: JSON.stringify(body) });

export function listarBandeja(filtro: FiltroBandeja): Promise<Bandeja> {
  const params = new URLSearchParams({ estado: filtro.estados.join(",") });
  if (filtro.categoria) params.set("categoria", filtro.categoria);
  if (filtro.idTipo) params.set("idTipo", String(filtro.idTipo));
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
export const validar = (id: string, solicitud: SolicitudValidacion) => post<Resultado>(accion(id, "validar"), solicitud);
export const derivar = (id: string, idEntidad: number) => post<Resultado>(accion(id, "derivar"), { idEntidad });
export const rechazar = (id: string, motivo?: string) => post<Resultado>(accion(id, "rechazar"), motivo ? { motivo } : {});
export const fusionar = (id: string, idIncidenteDestino: string) => post<Resultado>(accion(id, "fusionar"), { idIncidenteDestino });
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

/** Re-validate a restriction the reload could not re-map: move it to segments of the loaded graph or expire it. */
export const revalidarRestriccion = (idRestriccion: number, solicitud: SolicitudRevalidacion) =>
  post<ResultadoRevalidacion>(`/api/restricciones/${encodeURIComponent(String(idRestriccion))}/revalidar`, solicitud);

/** States the Sala de situación offers as filters, in the order of the state machine. */
export const ESTADOS_INCIDENTE = ["Pendiente", "Validado", "Derivado", "Resuelto", "Expirado", "Rechazado", "Fusionado"] as const;
/** States drawn on the Sala map: waiting for review or published. */
export const ESTADOS_ACTIVOS = ["Pendiente", "Validado", "Derivado"];
export const ROLES_REVISORES = ["Validador", "Administrador"];
export const ROLES_EQUIPO = ["Validador", "Cuadrilla", "Administrador"];
