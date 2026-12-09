import { apiUrl } from "./auth";

/** Alerta Cruceña account (Google or linked local team account), as returned by the API. */
export interface CuentaAlerta {
  id: string;
  email: string | null;
  nombre: string | null;
  roles: string[];
  estado: string;
  vinculadaLocal: boolean;
}

interface CuentaEnvelope { data: { cuenta: CuentaAlerta } }

const fallback = "No se pudo completar la solicitud. Intentá nuevamente.";

async function send(path: string, init?: RequestInit): Promise<Response> {
  const headers = new Headers(init?.headers);
  if (init?.body !== undefined && !headers.has("Content-Type")) headers.set("Content-Type", "application/json");
  return fetch(apiUrl(path), { ...init, credentials: "include", headers });
}

/** Request with the Alerta Cruceña session cookies, renewing the session once when it answers 401. */
export async function alertaFetch(path: string, init?: RequestInit): Promise<Response> {
  const response = await send(path, init);
  if (response.status !== 401) return response;
  const refreshed = await send("/api/auth/alerta/refresh", { method: "POST" });
  return refreshed.ok ? send(path, init) : response;
}

/** The `detail` of an API problem response, or `message`. */
export async function problem(response: Response, message = fallback): Promise<Error> {
  try {
    const body = await response.json();
    if (typeof body?.detail === "string" && body.detail) return new Error(body.detail);
  } catch {
    /* sin cuerpo JSON */
  }
  return new Error(message);
}

async function cuentaFrom(response: Response): Promise<CuentaAlerta> {
  if (!response.ok) throw await problem(response);
  return ((await response.json()) as CuentaEnvelope).data.cuenta;
}

/** The signed-in account, refreshing the session once; null without a session. */
export async function getCuentaAlerta(): Promise<CuentaAlerta | null> {
  let response = await send("/api/cuentas/yo");
  if (response.status === 401) {
    const refreshed = await send("/api/auth/alerta/refresh", { method: "POST" });
    if (!refreshed.ok) return null;
    response = await send("/api/cuentas/yo");
    if (response.status === 401) return null;
  }
  return cuentaFrom(response);
}

export async function signInWithGoogle(idToken: string, rememberMe = false): Promise<CuentaAlerta> {
  return cuentaFrom(await send("/api/auth/google", { method: "POST", body: JSON.stringify({ idToken, rememberMe }) }));
}

export async function signInLocalAlerta(login: string, password: string, rememberMe = false): Promise<CuentaAlerta> {
  return cuentaFrom(await send("/api/auth/alerta/local", { method: "POST", body: JSON.stringify({ login, password, rememberMe }) }));
}

export async function vincularCuentaLocal(login: string, password: string): Promise<CuentaAlerta> {
  return cuentaFrom(await send("/api/cuentas/yo/vincular-local", { method: "POST", body: JSON.stringify({ login, password }) }));
}

export async function logoutAlerta(): Promise<void> {
  await send("/api/auth/alerta/logout", { method: "POST" });
}

/** Deletes the account: places and devices are removed, reports stay anonymous (D19). */
export async function eliminarCuentaAlerta(): Promise<void> {
  const response = await send("/api/cuentas/yo", { method: "DELETE" });
  if (!response.ok) throw await problem(response, "No pudimos eliminar tu cuenta. Volvé a intentar en unos minutos.");
}
