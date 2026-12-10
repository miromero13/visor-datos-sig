import { afterEach, describe, expect, it, vi } from "vitest";
import { estadoCuadrillaAhora, listarCuadrillasEnTurno, SIN_CONEXION_MS, type CuadrillaEnTurno } from "./alertaCuadrillas";
import { fusionar, rechazar, validar } from "./alertaEquipo";

/** Crews on shift (S30 C7, D1; T58) and the delayed-send keepalive of D2. Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
afterEach(() => vi.unstubAllGlobals());

const norte: CuadrillaEnTurno = {
  idCuenta: "c-norte", nombre: "Cuadrilla de prueba", lat: -17.78, lon: -63.18, ultimaPosicionEn: "2026-12-10T20:00:00Z",
  ejecucionesEnCola: 0, estado: "EnRuta", ordenesAbiertas: 1, idOrdenEnCurso: "o1",
};

describe("listarCuadrillasEnTurno (C7)", () => {
  it("reads GET /api/cuadrillas/en-turno with the session", async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { data: { items: [norte] }, meta: {} }));
    vi.stubGlobal("fetch", fetchMock);
    await expect(listarCuadrillasEnTurno()).resolves.toEqual([norte]);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/cuadrillas/en-turno");
    expect(fetchMock.mock.calls[0][1].credentials).toBe("include");
  });

  it("returns the API detail of a 403 as is", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(json(403, { detail: "Solo Validador o Administrador." })));
    await expect(listarCuadrillasEnTurno()).rejects.toMatchObject({ message: "Solo Validador o Administrador.", status: 403 });
  });
});

describe("estadoCuadrillaAhora", () => {
  const ahora = new Date("2026-12-10T20:02:00Z");
  it("turns a crew without a point for more than 120 s into SinConexion; 120 s exactly is still online", () => {
    expect(SIN_CONEXION_MS).toBe(120_000);
    expect(estadoCuadrillaAhora(norte, ahora)).toBe("EnRuta");
    expect(estadoCuadrillaAhora(norte, new Date("2026-12-10T20:02:00.001Z"))).toBe("SinConexion");
    expect(estadoCuadrillaAhora({ ...norte, estado: "EnTurno" }, new Date("2026-12-10T20:01:00Z"))).toBe("EnTurno");
  });
  it("keeps the API's SinConexion", () => {
    expect(estadoCuadrillaAhora({ ...norte, estado: "SinConexion" }, new Date("2026-12-10T20:00:10Z"))).toBe("SinConexion");
  });
});

describe("delayed sends (D2): keepalive", () => {
  it("sends validar, rechazar and fusionar with keepalive only when asked", async () => {
    const fetchMock = vi.fn().mockImplementation(async () => json(200, { data: { incidente: {}, restricciones: [] } }));
    vi.stubGlobal("fetch", fetchMock);
    await validar("a", { tramos: [1] }, { keepalive: true });
    await rechazar("a", "Fuera de zona", { keepalive: true });
    await fusionar("a", "b", { keepalive: true });
    await validar("a", { tramos: [1] });
    expect(fetchMock.mock.calls.map(([url, init]) => [url, init.keepalive])).toEqual([
      ["/api/incidentes/a/validar", true],
      ["/api/incidentes/a/rechazar", true],
      ["/api/incidentes/a/fusionar", true],
      ["/api/incidentes/a/validar", undefined],
    ]);
    expect(JSON.parse(fetchMock.mock.calls[1][1].body)).toEqual({ motivo: "Fuera de zona" });
  });
});
