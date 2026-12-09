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
export interface DetalleIncidente { incidente: IncidenteEquipo; tramosSugeridos: number[]; sugerenciaFusion: SugerenciaFusion | null; restricciones: RestriccionIncidente[] }
export interface Bandeja { items: IncidenteEquipo[]; total: number; page: number; pageSize: number; restriccionesSinRemapear: number | null }
export interface FiltroBandeja { estados: string[]; categoria?: string | null; idTipo?: number | null; page?: number; pageSize?: number }
export interface Entidad { idEntidad: number; nombre: string; canalOficialUrl: string | null; canalOficialTexto: string | null; verificado: boolean; activa: boolean }
export interface RestriccionSinRemapear { idRestriccion: number; idTramo: number; idInstantanea: number; tipo: string; factor: number | null; desde: string; hasta: string | null; incidente: IncidenteEquipo | null }
export interface RestriccionVigente { idTramo: number; tipo: string; factor: number | null; desde: string; hasta: string | null }
export interface SolicitudValidacion { idTipo?: number; vigenciaHoras?: number; hastaResolver?: boolean; tramos?: number[] }

/** Error with the HTTP status, so the panel can tell a refusal (403) from other failures. */
export class ApiError extends Error {
  constructor(message: string, readonly status: number) { super(message); }
}

async function leer<T>(path: string, init?: RequestInit): Promise<T> {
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

export const obtenerDetalle = (id: string) => leer<DetalleIncidente>(`/api/incidentes/${encodeURIComponent(id)}`);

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

export async function listarEntidades(): Promise<Entidad[]> {
  return (await leer<{ items: Entidad[] }>("/api/admin/entidades")).items;
}

export async function restriccionesSinRemapear(): Promise<RestriccionSinRemapear[]> {
  return (await leer<{ restricciones: RestriccionSinRemapear[] }>("/api/restricciones/sin-remapear")).restricciones;
}

export async function restriccionesVigentes(): Promise<RestriccionVigente[]> {
  return (await leer<{ restricciones: RestriccionVigente[] }>("/api/restricciones/vigentes")).restricciones;
}

/** States the Sala de situación offers as filters, in the order of the state machine. */
export const ESTADOS_INCIDENTE = ["Pendiente", "Validado", "Derivado", "Resuelto", "Expirado", "Rechazado", "Fusionado"] as const;
/** States drawn on the Sala map: waiting for review or published. */
export const ESTADOS_ACTIVOS = ["Pendiente", "Validado", "Derivado"];
export const ROLES_REVISORES = ["Validador", "Administrador"];
export const ROLES_EQUIPO = ["Validador", "Cuadrilla", "Administrador"];
