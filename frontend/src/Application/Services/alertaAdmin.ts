import type { CuentaAlerta } from "./alertaAuth";
import { leer } from "./alertaEquipo";

/**
 * Alerta Cruceña administration (Administrador only; T34): responsible entities and incident types
 * (`backend/docs/incidentes.md`), accounts and roles (`backend/docs/cuentas.md`). The rain thresholds live in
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
/** Response of `PUT /api/admin/tipos-incidente/{id}`; `factorPenalizacion` in thousandths (1000 = ×1). */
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
}
/** Only the fields sent change. */
export interface CambioTipo { factorPenalizacion?: number; radioPenalizacionM?: number; vigenciaPorDefectoHoras?: number }
export interface CuentaAdmin extends CuentaAlerta { fechaAlta: string; ultimoAcceso: string | null }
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

export const actualizarTipo = (id: number, cambio: CambioTipo) => leer<TipoAdmin>(`/api/admin/tipos-incidente/${id}`, json("PUT", cambio));

export function listarCuentas({ q = "", page = 1, pageSize = CUENTAS_PAGE_SIZE }: { q?: string; page?: number; pageSize?: number } = {}): Promise<PaginaCuentas> {
  const params = new URLSearchParams();
  if (q.trim()) params.set("q", q.trim());
  params.set("page", String(page));
  params.set("pageSize", String(pageSize));
  return leer<PaginaCuentas>(`/api/admin/cuentas?${params}`);
}

const cuenta = (id: string) => `/api/admin/cuentas/${encodeURIComponent(id)}`;
export const asignarRoles = async (id: string, roles: string[]) => (await leer<{ cuenta: CuentaAdmin }>(`${cuenta(id)}/roles`, json("PUT", { roles }))).cuenta;
export const historialRoles = async (id: string) => (await leer<{ items: CambioRol[] }>(`${cuenta(id)}/historial-roles`)).items ?? [];
export const vincularUsuarioLocal = async (id: string, login: string) =>
  (await leer<{ cuenta: CuentaAdmin }>(`${cuenta(id)}/usuario-local`, json("PUT", { login: login.trim() }))).cuenta;
export const crearCuentaLocal = async (login: string, roles: string[]) =>
  (await leer<{ cuenta: CuentaAdmin }>("/api/admin/cuentas/local", json("POST", { login: login.trim(), roles }))).cuenta;
