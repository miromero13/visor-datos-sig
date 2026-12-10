import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { barrasPronostico, getPronosticoLluvia, type PronosticoLluvia } from "./alertaClima";

/** Hourly rain series (C4 `GET /api/public/clima/pronostico`; T54, S29 phase 1 item 12). Fixtures are test data only. */

const json = (status: number, body: unknown) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

const pronostico: PronosticoLluvia = {
  generadoEn: "2026-12-10T20:05:00Z",
  fuente: "Open-Meteo",
  umbralMmHora: 8,
  horas: [
    { hora: "2026-12-10T19:00:00Z", precipitacionMm: 1.2, observada: true },
    { hora: "2026-12-10T20:00:00Z", precipitacionMm: 9.6, observada: false },
    { hora: "2026-12-10T21:00:00Z", precipitacionMm: 8, observada: false },
    { hora: "2026-12-10T22:00:00Z", precipitacionMm: 0, observada: false },
  ],
};

describe("getPronosticoLluvia", () => {
  it("reads the public hourly series without cookies", async () => {
    fetchMock.mockResolvedValue(json(200, { data: pronostico, meta: {} }));
    expect(await getPronosticoLluvia()).toEqual(pronostico);
    const [url, init] = fetchMock.mock.calls[0];
    expect(String(url)).toBe("/api/public/clima/pronostico");
    expect(init?.credentials).toBeUndefined();
  });

  it("passes the API detail of a failure, or a fixed message", async () => {
    fetchMock.mockResolvedValueOnce(json(503, { detail: "El pronóstico no está disponible." }));
    await expect(getPronosticoLluvia()).rejects.toThrow("El pronóstico no está disponible.");
    fetchMock.mockResolvedValueOnce(new Response("", { status: 500 }));
    await expect(getPronosticoLluvia()).rejects.toThrow("No pudimos cargar el pronóstico de lluvia. Volvé a intentar en unos minutos.");
  });
});

describe("barrasPronostico", () => {
  it("scales the bars to the highest of rain and threshold, flags the ones at or over the threshold and labels La Paz hours", () => {
    const { barras, escalaMm, umbralPorcentaje } = barrasPronostico(pronostico);
    expect(escalaMm).toBe(9.6);
    expect(umbralPorcentaje).toBeCloseTo((8 / 9.6) * 100);
    expect(barras.map((b) => [b.etiqueta, b.sobreUmbral, b.observada])).toEqual([["15", false, true], ["16", true, false], ["17", true, false], ["18", false, false]]);
    expect(barras[1].altura).toBeCloseTo(100);
    expect(barras[3].altura).toBe(2);
    expect(barras[1].texto).toBe("16:00 · 9,6 mm previstos");
    expect(barras[0].texto).toBe("15:00 · 1,2 mm observados");
  });

  it("flags nothing and has no threshold line without a calibrated threshold", () => {
    const { barras, umbralPorcentaje } = barrasPronostico({ ...pronostico, umbralMmHora: null });
    expect(barras.some((b) => b.sobreUmbral)).toBe(false);
    expect(umbralPorcentaje).toBeNull();
  });

  it("handles an empty series", () => {
    expect(barrasPronostico({ ...pronostico, horas: [] })).toEqual({ barras: [], escalaMm: 8, umbralPorcentaje: 100 });
  });
});
