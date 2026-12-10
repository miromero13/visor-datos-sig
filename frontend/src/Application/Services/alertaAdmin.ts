import type { CuentaAlerta } from "./alertaAuth";
import { leer } from "./alertaEquipo";

/**
 * Alerta Cruceña administration (Administrador only; T34, T35): responsible entities and incident types
 * (`backend/docs/incidentes.md`), accounts and roles (`backend/docs/cuentas.md`), operational metrics. The rain thresholds live in
 * `alertaClima.ts`. API refusals keep their `detail` (`ApiError`), so the screens show them as returned.
 */

/** `GET /api/admin/entidades`: every entity, active or not. */
export interface EntidadAdmin {
  idEntidad: number;
  nombre: string;
  canalOficialUrl: string | null;
  canalOficialTexto: string | null;
  verificado: boolean;
  fuenteVerificacion: string | null;
  activa: boolean;
}
export type DatosEntidad = Omit<EntidadAdmin, "idEntidad">;
/**
 * An item of `GET /api/admin/tipos-incidente` and the response of `PUT /api/admin/tipos-incidente/{id}`, with the saved
 * values; `factorPenalizacion` in thousandths (1000 = ×1). Factor and radius stay null until an administrator sets them.
 */
export interface TipoAdmin {
  idTipo: number;
  codigo: string;
  categoria: string;
  nombre: string;
  restriccionRuteo: string;
  factorPenalizacion: number | null;
  radioPenalizacionM: number | null;
  vigenciaPorDefectoHoras: number | null;
  vigenciaHastaResolver: boolean;
  muestraAvisoSeguridad: boolean;
  /** T63: lower ranks first; null is unassigned, older responses may omit it. */
  prioridad?: number | null;
  /** T74: validated incidents of this type generate crew orders; older responses may omit it. */
  generaOrdenCuadrilla?: boolean;
}
/** Only the fields sent change; an explicit null clears the priority. */
export interface CambioTipo {
  factorPenalizacion?: number;
  radioPenalizacionM?: number;
  vigenciaPorDefectoHoras?: number;
  prioridad?: number | null;
  generaOrdenCuadrilla?: boolean;
}
export interface CuentaAdmin extends CuentaAlerta { fechaAlta: string; ultimoAcceso: string | null; codigoCuadrilla?: string | null }
export interface PaginaCuentas { items: CuentaAdmin[]; total: number; page: number; pageSize: number }
/** `asignadoPor`: the administrator's account id, `configuracion` (initial administrators) or `sistema`. */
export interface CambioRol { rol: string; accion: "Asignado" | "Retirado" | string; asignadoPor: string; fecha: string }

export const ROLES_ALERTA = ["Ciudadano", "Validador", "Cuadrilla", "Administrador"] as const;
export const ROLES_DEL_EQUIPO = ["Validador", "Cuadrilla", "Administrador"] as const;
export const CUENTAS_PAGE_SIZE = 20;

/** Name to show for an account: its name, else its email, else a neutral label (never an invented name). */
export const nombreCuenta = (c: Pick<CuentaAlerta, "nombre" | "email">) => c.nombre?.trim() || c.email || "Cuenta sin nombre";

const json = (method: string, body: unknown): RequestInit => ({ method, body: JSON.stringify(body) });

export async function listarEntidades(): Promise<EntidadAdmin[]> {
  return (await leer<{ items: EntidadAdmin[] }>("/api/admin/entidades")).items ?? [];
}
export const crearEntidad = (datos: DatosEntidad) => leer<EntidadAdmin>("/api/admin/entidades", json("POST", datos));
export const actualizarEntidad = (id: number, datos: DatosEntidad) => leer<EntidadAdmin>(`/api/admin/entidades/${id}`, json("PUT", datos));

/** Category names of the catalog (`CategoriasIncidente` in the API), in its order. */
export const CATEGORIAS_INCIDENTE = [
  { categoria: "AguaDrenaje", nombre: "Agua y drenaje" },
  { categoria: "TransitoVias", nombre: "Tránsito y vías" },
  { categoria: "ServiciosLimpieza", nombre: "Servicios y limpieza" },
  { categoria: "Riesgo", nombre: "Riesgo" },
] as const;

/** `GET /api/admin/tipos-incidente`: every type with its saved duration, factor, radius, priority and crew-order switch (if returned). */
export async function listarTipos(): Promise<TipoAdmin[]> {
  return (await leer<{ items: TipoAdmin[] }>("/api/admin/tipos-incidente")).items ?? [];
}
export const actualizarTipo = (id: number, cambio: CambioTipo) => leer<TipoAdmin>(`/api/admin/tipos-incidente/${id}`, json("PUT", cambio));

/** Observed hours (p50 = median; p90: 9 of 10 took that long or less); null without samples. */
export interface MedidaHoras { muestras: number; p50: number | null; p90: number | null }
export interface MetricaTipo {
  idTipo: number;
  codigo: string;
  nombre: string;
  categoria: string;
  cantidad: number;
  vigenciaPorDefectoHoras: number;
  horasHastaValidar: MedidaHoras;
  horasHastaDerivar: MedidaHoras;
  horasHastaResolver: MedidaHoras;
}
/** `GET /api/admin/metricas` (T35, D37, D41): operational metrics from our own data, without personal data. */
export interface Metricas {
  periodo: { desde: string; hasta: string };
  incidentes: {
    total: number;
    porEstado: Record<string, number>;
    porCategoria: { categoria: string; nombre: string; cantidad: number }[];
    porTipo: MetricaTipo[];
  };
  rutas: { total: number; items: { canal: string; motor: string; resultado: string; cantidad: number }[] };
  ordenesCuadrilla: { total: number; porEstado: Record<string, number>; porTipo: Record<string, number> };
}

/** Without a window the API uses the last 30 days; `desde`/`hasta` are ISO 8601 (at most 366 days apart). */
export function obtenerMetricas(periodo: { desde?: string; hasta?: string } = {}): Promise<Metricas> {
  const params = new URLSearchParams();
  if (periodo.desde) params.set("desde", periodo.desde);
  if (periodo.hasta) params.set("hasta", periodo.hasta);
  const query = params.toString();
  return leer<Metricas>(`/api/admin/metricas${query ? `?${query}` : ""}`);
}

/** `rol` (T51) keeps only the accounts with that role, e.g. `Cuadrilla`. */
export function listarCuentas({ q = "", rol = "", page = 1, pageSize = CUENTAS_PAGE_SIZE }: { q?: string; rol?: string; page?: number; pageSize?: number } = {}): Promise<PaginaCuentas> {
  const params = new URLSearchParams();
  if (q.trim()) params.set("q", q.trim());
  if (rol) params.set("rol", rol);
  params.set("page", String(page));
  params.set("pageSize", String(pageSize));
  return leer<PaginaCuentas>(`/api/admin/cuentas?${params}`);
}

const cuenta = (id: string) => `/api/admin/cuentas/${encodeURIComponent(id)}`;
export const asignarRoles = async (id: string, roles: string[]) => (await leer<{ cuenta: CuentaAdmin }>(`${cuenta(id)}/roles`, json("PUT", { roles }))).cuenta;
export const actualizarCodigoCuadrilla = async (id: string, codigoCuadrilla: string | null) =>
  (await leer<{ cuenta: CuentaAdmin }>(cuenta(id), json("PATCH", { codigoCuadrilla }))).cuenta;
export const historialRoles = async (id: string) => (await leer<{ items: CambioRol[] }>(`${cuenta(id)}/historial-roles`)).items ?? [];
export const vincularUsuarioLocal = async (id: string, login: string) =>
  (await leer<{ cuenta: CuentaAdmin }>(`${cuenta(id)}/usuario-local`, json("PUT", { login: login.trim() }))).cuenta;
export const crearCuentaLocal = async (login: string, roles: string[]) =>
  (await leer<{ cuenta: CuentaAdmin }>("/api/admin/cuentas/local", json("POST", { login: login.trim(), roles }))).cuenta;

/** A new team member (T51): `login` blank means the email is the local user; the password goes as typed. */
export interface NuevoIntegrante { email: string; nombre: string; login: string; password: string; roles: string[] }
/**
 * `POST /api/admin/cuentas/equipo` (T51): creates the local user with its initial password and the linked Alerta account
 * (email, name, roles) in one step. The person enters with that user and password, or with Google using the same email.
 */
export async function crearIntegrante({ email, nombre, login, password, roles }: NuevoIntegrante): Promise<CuentaAdmin> {
  const body = { email: email.trim(), nombre: nombre.trim(), ...(login.trim() ? { login: login.trim() } : {}), password, roles };
  return (await leer<{ cuenta: CuentaAdmin }>("/api/admin/cuentas/equipo", json("POST", body))).cuenta;
}
