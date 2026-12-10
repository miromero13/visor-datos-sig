import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import { cargarCapaAnalisisSala, esCapaAnalisisSala, limpiarCapaAnalisisSala } from "./capasAnalisisSala";

/** Analysis layers turned on from the Sala «Capas» panel (T54, S29 item 11, D3): the existing loaders and drawers, no new data. */

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const poligono = { type: "Polygon", coordinates: [[[-63.18, -17.78], [-63.17, -17.78], [-63.17, -17.77], [-63.18, -17.78]]] };
const linea = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] };
let fetchMock: ReturnType<typeof vi.fn>;
const urls = () => fetchMock.mock.calls.map(([u]) => String(u));

beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

const mapa = () => { const fake = new FakeMap({}); return { fake, map: fake as unknown as GLMap }; };
const ahora = new Date("2026-12-10T20:00:00Z");

describe("capas de análisis de la Sala", () => {
  it("knows which panel rows are analysis layers", () => {
    expect(["servicios", "susceptibilidad", "concentracion", "accesibilidad"].every(esCapaAnalisisSala)).toBe(true);
    expect(["reportes", "restricciones", "cuadrillas", "sentinel1"].some(esCapaAnalisisSala)).toBe(false);
  });

  it("services: public list drawn as points, with the API source", async () => {
    fetchMock.mockResolvedValue(json({ data: { items: [{ id: "h1", tipo: "Hospital", nombre: "Hospital Japonés", lat: -17.77, lon: -63.17 }], fuente: "OpenStreetMap", fecha: "2026-11-01", nota: null } }));
    const { fake, map } = mapa();
    expect(await cargarCapaAnalisisSala(map, "servicios", { ahora })).toEqual({ nota: "Fuente: OpenStreetMap · 2026-11-01" });
    expect(urls()).toEqual(["/api/public/servicios"]);
    expect(fake.sources.get("analisis-servicios").data.features).toHaveLength(1);
  });

  it("susceptibility: segments of the visible map", async () => {
    fetchMock.mockResolvedValue(json({ data: { idInstantanea: 3, versionModelo: "v1", fuente: "AHP", fechaModelo: "2026-10-01", clases: [], tramos: { type: "FeatureCollection", features: [{ type: "Feature", geometry: linea, properties: { idTramo: 7, indice: 0.72, clase: "Alta", versionModelo: "v1" } }] }, nota: "Es un índice, no una predicción." } }));
    const { fake, map } = mapa();
    expect(await cargarCapaAnalisisSala(map, "susceptibilidad", { ahora })).toEqual({ nota: "Es un índice, no una predicción." });
    expect(urls()[0]).toBe("/api/analisis/susceptibilidad?bbox=-63.25%2C-17.85%2C-63.1%2C-17.7");
    expect(fake.sources.get("analisis-susceptibilidad").data.features).toHaveLength(1);
  });

  it("concentration: Gi* over the last 30 days", async () => {
    fetchMock.mockResolvedValue(json({ data: { desde: "", hasta: "", categoria: null, idTipo: null, anillos: 1, alfa: 0.05, celdasAnalizadas: 10, reportes: 4, reportesFueraDelArea: 0, zonas: { type: "FeatureCollection", features: [{ type: "Feature", geometry: poligono, properties: { idHex: "x", reportes: 3, vecinos: 6, z: 2.7, p: 0.007, concentracion: "Alta" } }] }, metodo: "Gi*", aviso: "No indica causa.", nota: null } }));
    const { fake, map } = mapa();
    expect(await cargarCapaAnalisisSala(map, "concentracion", { ahora })).toEqual({ nota: "No indica causa." });
    const url = new URL(urls()[0], "http://x");
    expect(url.pathname).toBe("/api/analisis/concentracion");
    expect(url.searchParams.get("desde")).toBe("2026-11-10T20:00:00.000Z");
    expect(url.searchParams.get("hasta")).toBe("2026-12-10T20:00:00.000Z");
    expect(fake.sources.get("analisis-concentracion").data.features).toHaveLength(1);
  });

  it("accessibility: current scenario to hospitals in the visible map", async () => {
    fetchMock.mockResolvedValue(json({ data: { escenario: "Actual", idEscenario: null, servicio: "Hospital", instante: "", hexagonos: { type: "FeatureCollection", features: [{ type: "Feature", geometry: poligono, properties: { idHex: "x", costoMs: 60000, minutos: 1, costoMsBase: 60000, minutosBase: 1, diferenciaMinutos: 0, poblacion: null } }] }, resumen: null, umbral: { minutos: null, justificacion: null, poblacionSobreUmbral: null, poblacionSinRuta: null, poblacionSinDato: null, nota: "Umbral sin justificar." }, fuentes: {}, calculo: { ms: 3, enCache: true, calculadoEn: "" } } }));
    const { fake, map } = mapa();
    expect(await cargarCapaAnalisisSala(map, "accesibilidad", { ahora })).toEqual({ nota: "Umbral sin justificar." });
    const url = new URL(urls()[0], "http://x");
    expect(url.pathname).toBe("/api/analisis/accesibilidad");
    expect(url.searchParams.get("escenario")).toBe("Actual");
    expect(url.searchParams.get("servicio")).toBe("Hospital");
    expect(url.searchParams.get("bbox")).toBe("-63.25,-17.85,-63.1,-17.7");
    expect(fake.sources.get("analisis-accesibilidad").data.features).toHaveLength(1);
  });

  it("passes the API error and draws nothing", async () => {
    fetchMock.mockResolvedValue(json({ detail: "Todavía no hay susceptibilidad cargada." }, 404));
    const { fake, map } = mapa();
    await expect(cargarCapaAnalisisSala(map, "susceptibilidad", { ahora })).rejects.toThrow("Todavía no hay susceptibilidad cargada.");
    expect(fake.sources.get("analisis-susceptibilidad")).toBeUndefined();
  });

  it("clears a layer", () => {
    const { fake, map } = mapa();
    (["servicios", "susceptibilidad", "concentracion", "accesibilidad"] as const).forEach((c) => limpiarCapaAnalisisSala(map, c));
    ["analisis-servicios", "analisis-susceptibilidad", "analisis-concentracion", "analisis-accesibilidad"].forEach((s) => expect(fake.sources.get(s).data.features).toHaveLength(0));
  });
});
