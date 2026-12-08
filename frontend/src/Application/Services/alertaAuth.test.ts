import { afterEach, describe, expect, it, vi } from "vitest";
import { eliminarCuentaAlerta, getCuentaAlerta, logoutAlerta, signInLocalAlerta, signInWithGoogle, vincularCuentaLocal } from "./alertaAuth";

const cuenta = { id: "c1", email: "ana@example.com", nombre: "Ana Pérez", roles: ["Ciudadano"], estado: "Activa", vinculadaLocal: false };
const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": status >= 400 ? "application/problem+json" : "application/json" } });

afterEach(() => vi.unstubAllGlobals());

describe("alertaAuth", () => {
  it("posts the Google credential to /api/auth/google with cookies and returns the account", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { cuenta, accessToken: "a", refreshToken: "r" } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(signInWithGoogle("google-id-token")).resolves.toEqual(cuenta);
    const [url, init] = fetchMock.mock.calls[0];
    expect(url).toBe("/api/auth/google");
    expect(init.method).toBe("POST");
    expect(init.credentials).toBe("include");
    expect(JSON.parse(init.body)).toEqual({ idToken: "google-id-token", rememberMe: false });
  });

  it("surfaces the API detail when Google sign-in is rejected", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json(401, { detail: "No pudimos validar tu inicio de sesión con Google. Volvé a intentar." })));
    await expect(signInWithGoogle("x")).rejects.toThrow("No pudimos validar tu inicio de sesión con Google. Volvé a intentar.");
  });

  it("refreshes once when the account session expired and returns null without a session", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(401, {}))
      .mockResolvedValueOnce(json(200, { data: { cuenta } }))
      .mockResolvedValueOnce(json(200, { data: { cuenta } }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(getCuentaAlerta()).resolves.toEqual(cuenta);
    expect(fetchMock.mock.calls.map(([url, init]) => `${init?.method ?? "GET"} ${url}`)).toEqual(["GET /api/cuentas/yo", "POST /api/auth/alerta/refresh", "GET /api/cuentas/yo"]);

    vi.stubGlobal("fetch", vi.fn().mockResolvedValueOnce(json(401, {})).mockResolvedValueOnce(json(401, {})));
    await expect(getCuentaAlerta()).resolves.toBeNull();
  });

  it("uses the account endpoints for local sign-in, linking, logout and deletion", async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { data: { cuenta } }))
      .mockResolvedValueOnce(json(200, { data: { cuenta: { ...cuenta, vinculadaLocal: true } } }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }));
    vi.stubGlobal("fetch", fetchMock);
    await signInLocalAlerta("luis", "clave", true);
    await expect(vincularCuentaLocal("luis", "clave")).resolves.toMatchObject({ vinculadaLocal: true });
    await logoutAlerta();
    await eliminarCuentaAlerta();
    expect(fetchMock.mock.calls.map(([url, init]) => `${init.method} ${url}`)).toEqual([
      "POST /api/auth/alerta/local",
      "POST /api/cuentas/yo/vincular-local",
      "POST /api/auth/alerta/logout",
      "DELETE /api/cuentas/yo",
    ]);
    expect(JSON.parse(fetchMock.mock.calls[0][1].body)).toEqual({ login: "luis", password: "clave", rememberMe: true });
  });
});
