import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import {
  BARRAS_LINEA_TIEMPO, MINUTOS_LINEA_TIEMPO, PASO_REPETIR_MIN, TICK_REPETIR_MS, TICK_REPETIR_REDUCIDO_MS,
  barrasLineaTiempo, curvaLluvia, incidentesEn, restriccionesEn, useLineaTiempo,
} from "./useLineaTiempo";
import type { LineaTiempoSala } from "@/Application/Services/alertaSala";

/** Timeline of the last 6 h and «Repetir 6 h» (S30 C6, plan phase 3; T58). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const DESDE = "2026-12-10T14:00:00Z";
const HASTA = "2026-12-10T20:00:00Z";
const cubetas = Array.from({ length: 36 }, (_, i) => ({ inicio: new Date(Date.parse(DESDE) + i * 600_000).toISOString(), reportes: i === 0 ? 3 : i === 35 ? 1 : 0 }));
const datos: LineaTiempoSala = {
  desde: DESDE, hasta: HASTA, cubetas,
  incidentes: [
    { id: "a", codigo: "AC-A", idTipo: 3, categoria: "AguaDrenaje", lat: -17.78, lon: -63.18, reportadoEn: "2026-12-10T14:05:00Z", validadoEn: "2026-12-10T14:20:00Z", cerradoEn: "2026-12-10T16:00:00Z", estado: "Resuelto" },
    { id: "b", codigo: "AC-B", idTipo: 4, categoria: null, lat: -17.77, lon: -63.17, reportadoEn: "2026-12-10T19:55:00Z", validadoEn: null, cerradoEn: null, estado: "Pendiente" },
  ],
  restricciones: [
    { id: 1, idIncidente: "a", tipo: "Bloqueo", desde: "2026-12-10T14:20:00Z", hasta: "2026-12-10T16:00:00Z", geometria: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] } },
    { id: 2, idIncidente: null, tipo: "Penalizacion", desde: "2026-12-10T13:00:00Z", hasta: null, geometria: null },
  ],
  lluviaObservada: [{ hora: "2026-12-10T15:00:00Z", mm: 2 }, { hora: "2026-12-10T16:00:00Z", mm: 6.5 }],
};

let respuesta: { status: number; body: unknown } = { status: 200, body: { data: datos } };
const fetchMock = vi.fn(async (_url: string) => json(respuesta.status, respuesta.body));
const asentar = async () => { for (let i = 0; i < 5; i++) await act(async () => { await Promise.resolve(); }); };

beforeEach(() => {
  respuesta = { status: 200, body: { data: datos } };
  fetchMock.mockClear();
  vi.stubGlobal("fetch", fetchMock);
  vi.useFakeTimers({ toFake: ["setInterval", "clearInterval"] });
});
afterEach(() => { vi.useRealTimers(); vi.unstubAllGlobals(); });

describe("pure timeline helpers", () => {
  it("keeps the 36 bars of 10 min, the last ones when the window is not aligned, and marks the past", () => {
    expect(BARRAS_LINEA_TIEMPO).toBe(36);
    expect(MINUTOS_LINEA_TIEMPO).toBe(360);
    const barras = barrasLineaTiempo([{ inicio: "x", reportes: 9 }, ...cubetas], 14);
    expect(barras).toHaveLength(36);
    expect(barras[0].reportes).toBe(3);
    expect(barras.map((b) => b.pasada).slice(0, 3)).toEqual([true, false, false]);
  });

  it("places the observed rain by its hour and gives nothing without data", () => {
    expect(curvaLluvia(datos)).toEqual([{ x: 60, mm: 2 }, { x: 120, mm: 6.5 }]);
    expect(curvaLluvia({ ...datos, lluviaObservada: [] })).toEqual([]);
  });

  it("filters incidents and restrictions by the moment shown", () => {
    const t = new Date("2026-12-10T15:00:00Z");
    expect(incidentesEn(datos, t).map((i) => i.id)).toEqual(["a"]);
    expect(incidentesEn(datos, new Date("2026-12-10T16:30:00Z")).map((i) => i.id)).toEqual([]);
    expect(incidentesEn(datos, new Date(HASTA)).map((i) => i.id)).toEqual(["b"]);
    expect(restriccionesEn(datos, t).map((r) => r.id)).toEqual([1, 2]);
    expect(restriccionesEn(datos, new Date("2026-12-10T17:00:00Z")).map((r) => r.id)).toEqual([2]);
  });
});

describe("useLineaTiempo", () => {
  it("loads C6 only for reviewers and starts live", async () => {
    const inactivo = renderHook(() => useLineaTiempo({ activo: false, version: 0 }));
    expect(inactivo.result.current.datos).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();
    const { result } = renderHook(() => useLineaTiempo({ activo: true, version: 0 }));
    await asentar();
    expect(fetchMock.mock.calls[0][0]).toBe("/api/sala/linea-tiempo");
    expect(result.current.datos?.desde).toBe(DESDE);
    expect(result.current.minuto).toBe(360);
    expect(result.current.enVivo).toBe(true);
  });

  it("replays 6 h at 3 min every 120 ms from the start, pauses, and goes back live", async () => {
    const { result } = renderHook(() => useLineaTiempo({ activo: true, version: 0, movimientoReducido: () => false }));
    await asentar();
    expect(PASO_REPETIR_MIN).toBe(3);
    expect(TICK_REPETIR_MS).toBe(120);
    act(() => result.current.alternarRepetir());
    expect(result.current.reproduciendo).toBe(true);
    expect(result.current.minuto).toBe(0);
    expect(result.current.enVivo).toBe(false);
    act(() => { vi.advanceTimersByTime(TICK_REPETIR_MS * 10); });
    expect(result.current.minuto).toBe(30);
    expect(result.current.instante?.toISOString()).toBe("2026-12-10T14:30:00.000Z");
    act(() => result.current.alternarRepetir());
    expect(result.current.reproduciendo).toBe(false);
    act(() => { vi.advanceTimersByTime(1200); });
    expect(result.current.minuto).toBe(30);
    act(() => result.current.irA(200));
    expect(result.current.minuto).toBe(200);
    act(() => result.current.volverEnVivo());
    expect(result.current.minuto).toBe(360);
    expect(result.current.enVivo).toBe(true);
  });

  it("stops by itself at the end of the window, and runs at 400 ms per step with reduced motion", async () => {
    const { result } = renderHook(() => useLineaTiempo({ activo: true, version: 0, movimientoReducido: () => true }));
    await asentar();
    expect(TICK_REPETIR_REDUCIDO_MS).toBe(400);
    act(() => result.current.alternarRepetir());
    act(() => { vi.advanceTimersByTime(400); });
    expect(result.current.minuto).toBe(3);
    act(() => { vi.advanceTimersByTime(400 * 130); });
    expect(result.current.minuto).toBe(360);
    expect(result.current.reproduciendo).toBe(false);
    expect(result.current.enVivo).toBe(true);
  });

  it("does not reload while replaying, and reloads live on a new version", async () => {
    const { result, rerender } = renderHook(({ version }) => useLineaTiempo({ activo: true, version }), { initialProps: { version: 0 } });
    await asentar();
    act(() => result.current.irA(100));
    rerender({ version: 1 });
    await asentar();
    expect(fetchMock).toHaveBeenCalledTimes(1);
    act(() => result.current.volverEnVivo());
    rerender({ version: 2 });
    await asentar();
    expect(fetchMock).toHaveBeenCalledTimes(2);
  });

  it("reports the API error", async () => {
    respuesta = { status: 503, body: { detail: "La base de datos no responde." } };
    const { result } = renderHook(() => useLineaTiempo({ activo: true, version: 0 }));
    await asentar();
    expect(result.current.error).toBe("La base de datos no responde.");
  });
});
