import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useCuadrillasEnTurno } from "./useCuadrillasEnTurno";

/** Crews on shift in the Sala (S30 C7, D1; T58): the list of the API kept live by the hub. Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const crew = (idCuenta: string, nombre: string, extra: Record<string, unknown> = {}) => ({
  idCuenta, nombre, lat: -17.78, lon: -63.18, ultimaPosicionEn: "2026-12-10T20:00:00Z", ejecucionesEnCola: 0, estado: "EnTurno", ordenesAbiertas: 0, idOrdenEnCurso: null, ...extra,
});
let respuesta: { status: number; body: unknown } = { status: 200, body: { data: { items: [] } } };
const fetchMock = vi.fn(async (_url: string) => json(respuesta.status, respuesta.body));
/** Lets the fetch promises settle (timers are fake, so no `waitFor`). */
const asentar = async () => { for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve(); }); };

beforeEach(() => {
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
  vi.useFakeTimers({ toFake: ["Date", "setInterval", "clearInterval"] });
  vi.setSystemTime(new Date("2026-12-10T20:00:30Z"));
});
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); });

describe("useCuadrillasEnTurno", () => {
  it("does not call the API when inactive (a crew account)", async () => {
    const { result } = renderHook(() => useCuadrillasEnTurno({ activo: false, version: 0 }));
    expect(result.current.cuadrillas).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("loads the crews, moves one on PosicionCuadrillaActualizada, adds a new one and removes one on TurnoCuadrillaTerminado", async () => {
    respuesta = { status: 200, body: { data: { items: [crew("a", "Ana"), crew("b", "Beto")] } } };
    const { result } = renderHook(() => useCuadrillasEnTurno({ activo: true, version: 0 }));
    await asentar();
    expect(result.current.cuadrillas?.map((c) => c.idCuenta)).toEqual(["a", "b"]);
    expect(fetchMock.mock.calls[0][0]).toBe("/api/cuadrillas/en-turno");
    act(() => result.current.aplicarEvento("PosicionCuadrillaActualizada", crew("a", "Ana", { lat: -17.7, estado: "EnRuta", ultimaPosicionEn: "2026-12-10T20:00:25Z" })));
    expect(result.current.cuadrillas?.[0]).toMatchObject({ idCuenta: "a", lat: -17.7, estado: "EnRuta" });
    act(() => result.current.aplicarEvento("PosicionCuadrillaActualizada", crew("c", "Ceci", { ultimaPosicionEn: "2026-12-10T20:00:29Z" })));
    expect(result.current.cuadrillas?.map((c) => c.idCuenta)).toEqual(["a", "b", "c"]);
    act(() => result.current.aplicarEvento("TurnoCuadrillaTerminado", { idCuenta: "b" }));
    expect(result.current.cuadrillas?.map((c) => c.idCuenta)).toEqual(["a", "c"]);
    act(() => result.current.aplicarEvento("IncidenteReportado", { incidente: {} }));
    expect(result.current.cuadrillas).toHaveLength(2);
  });

  it("turns a crew «Sin conexión» once its last point is older than 120 s, without a new event", async () => {
    respuesta = { status: 200, body: { data: { items: [crew("a", "Ana")] } } };
    const { result } = renderHook(() => useCuadrillasEnTurno({ activo: true, version: 0 }));
    await asentar();
    expect(result.current.cuadrillas?.[0].estadoAhora).toBe("EnTurno");
    act(() => { vi.setSystemTime(new Date("2026-12-10T20:02:01Z")); vi.advanceTimersByTime(15_000); });
    expect(result.current.cuadrillas?.[0].estadoAhora).toBe("SinConexion");
  });

  it("reloads on a new version and reports the API error", async () => {
    respuesta = { status: 503, body: { detail: "La base de datos no responde." } };
    const { result, rerender } = renderHook(({ version }) => useCuadrillasEnTurno({ activo: true, version }), { initialProps: { version: 0 } });
    await asentar();
    expect(result.current.error).toBe("La base de datos no responde.");
    respuesta = { status: 200, body: { data: { items: [crew("a", "Ana")] } } };
    rerender({ version: 1 });
    await asentar();
    expect(result.current.cuadrillas).toHaveLength(1);
    expect(result.current.error).toBe("");
  });
});
