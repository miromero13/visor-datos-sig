import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import { CAPAS_SERVICIOS_SALA } from "@/Infrastructure/Maps/salaCapasAnalisis";
import { cargarCapaAnalisisSala, dibujarCapaAnalisisSala, esCapaAnalisisRapido, ordenarCapasAnalisisSala } from "./capasAnalisisSala";

/** Quick analysis layers of the Sala «Capas» panel (T54, D3; T66 styles): the loader only fetches, the drawer owns the map. */

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
const poligono = { type: "Polygon", coordinates: [[[-63.18, -17.78], [-63.17, -17.78], [-63.17, -17.77], [-63.18, -17.78]]] };
const linea = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] };
let fetchMock: ReturnType<typeof vi.fn>;
const urls = () => fetchMock.mock.calls.map(([u]) => String(u));

beforeEach(() => { fetchMock = vi.fn(); vi.stubGlobal("fetch", fetchMock); });
afterEach(() => vi.unstubAllGlobals());

/** FakeMap plus the style calls the Sala drawers use. */
const mapa = () => {
  const fake = new FakeMap({});
  const images = new Set<string>();
  Object.assign(fake, {
    hasImage: (id: string) => images.has(id),
    addImage: (id: string) => images.add(id),
    removeLayer: vi.fn((id: string) => fake.layers.delete(id)),
    getLayersOrder: () => [...fake.layers.keys()],
    moveLayer: vi.fn((id: string, antes: string) => {
      const layer = fake.layers.get(id);
      fake.layers.delete(id);
      const entries = [...fake.layers];
      entries.splice(entries.findIndex(([key]) => key === antes), 0, [id, layer]);
      fake.layers = new Map(entries);
    }),
  });
  return { fake, map: fake as unknown as GLMap };
};
const ahora = new Date("2026-12-10T20:00:00Z");
const hexagono = (minutos: number | null) => ({ type: "Feature", geometry: poligono, properties: { idHex: "x", costoMs: minutos === null ? null : minutos * 60000, minutos, costoMsBase: 60000, minutosBase: 1, diferenciaMinutos: 0, poblacion: null } });
const respuestaAccesibilidad = { data: { escenario: "Actual", idEscenario: null, servicio: "Hospital", instante: "", hexagonos: { type: "FeatureCollection", features: [hexagono(1)] }, resumen: { serviciosEnRed: 2 }, umbral: { minutos: null, justificacion: null, poblacionSobreUmbral: null, poblacionSinRuta: null, poblacionSinDato: null, nota: "Umbral sin justificar." }, fuentes: {}, calculo: { ms: 3, enCache: true, calculadoEn: "" } } };

describe("capas de análisis de la Sala", () => {
  it("knows which panel rows are quick analysis layers (services have their own catalog switches)", () => {
    expect(["susceptibilidad", "concentracion", "accesibilidad"].every(esCapaAnalisisRapido)).toBe(true);
    expect(["servicios", "reportes", "restricciones", "cuadrillas", "sentinel1"].some(esCapaAnalisisRapido)).toBe(false);
  });

  it("susceptibility: fetches the visible map and returns the payload without drawing it", async () => {
    fetchMock.mockResolvedValue(json({ data: { idInstantanea: 3, versionModelo: "v1", fuente: "AHP", fechaModelo: "2026-10-01", clases: [], tramos: { type: "FeatureCollection", features: [{ type: "Feature", geometry: linea, properties: { idTramo: 7, indice: 0.72, clase: "Alta", versionModelo: "v1" } }] }, nota: "Es un índice, no una predicción." } }));
    const { fake, map } = mapa();
    const r = await cargarCapaAnalisisSala(map, "susceptibilidad", ahora);
    expect(r.nota).toBe("Es un índice, no una predicción.");
    expect(r.dibujo?.capa).toBe("susceptibilidad");
    expect(r.dibujo?.datos.features).toHaveLength(1);
    expect(urls()[0]).toBe("/api/analisis/susceptibilidad?bbox=-63.25%2C-17.85%2C-63.1%2C-17.7");
    expect(fake.sources.size).toBe(0);
    dibujarCapaAnalisisSala(map, "susceptibilidad", r.dibujo);
    expect(fake.sources.get("analisis-susceptibilidad").data.features[0].properties).toMatchObject({ idTramo: 7, indice: 0.72, clase: "Alta", bandaSala: "alto" });
  });

  it("concentration: Gi* over the last 30 days, classified 95 % / 99 %", async () => {
    fetchMock.mockResolvedValue(json({ data: { desde: "", hasta: "", categoria: null, idTipo: null, anillos: 1, alfa: 0.05, celdasAnalizadas: 10, reportes: 4, reportesFueraDelArea: 0, zonas: { type: "FeatureCollection", features: [{ type: "Feature", geometry: poligono, properties: { idHex: "x", reportes: 3, vecinos: 6, z: 2.7, p: 0.007, concentracion: "Alta" } }] }, metodo: "Gi*", aviso: "No indica causa.", nota: null } }));
    const { fake, map } = mapa();
    const r = await cargarCapaAnalisisSala(map, "concentracion", ahora);
    expect(r.nota).toBe("No indica causa.");
    const url = new URL(urls()[0], "http://x");
    expect(url.pathname).toBe("/api/analisis/concentracion");
    expect(url.searchParams.get("desde")).toBe("2026-11-10T20:00:00.000Z");
    expect(url.searchParams.get("hasta")).toBe("2026-12-10T20:00:00.000Z");
    dibujarCapaAnalisisSala(map, "concentracion", r.dibujo);
    expect(fake.sources.get("analisis-concentracion").data.features[0].properties.bandaSala).toBe("p99");
  });

  it("accessibility: current scenario to hospitals in the visible map, with the summary for «Sin ruta»", async () => {
    fetchMock.mockResolvedValue(json(respuestaAccesibilidad));
    const { fake, map } = mapa();
    const r = await cargarCapaAnalisisSala(map, "accesibilidad", ahora);
    expect(r).toMatchObject({ nota: "Umbral sin justificar.", dibujo: { capa: "accesibilidad", resumen: { serviciosEnRed: 2 } } });
    const url = new URL(urls()[0], "http://x");
    expect(url.pathname).toBe("/api/analisis/accesibilidad");
    expect(url.searchParams.get("escenario")).toBe("Actual");
    expect(url.searchParams.get("servicio")).toBe("Hospital");
    expect(url.searchParams.get("bbox")).toBe("-63.25,-17.85,-63.1,-17.7");
    expect(dibujarCapaAnalisisSala(map, "accesibilidad", r.dibujo)).toEqual({ nota: null });
    expect(fake.sources.get("analisis-accesibilidad").data.features[0].properties.bandaSala).toBe("menos10");
  });

  it("passes the API error and draws nothing", async () => {
    fetchMock.mockResolvedValue(json({ detail: "Todavía no hay susceptibilidad cargada." }, 404));
    const { fake, map } = mapa();
    await expect(cargarCapaAnalisisSala(map, "susceptibilidad", ahora)).rejects.toThrow("Todavía no hay susceptibilidad cargada.");
    expect(fake.sources.get("analisis-susceptibilidad")).toBeUndefined();
  });

  it("clears a drawn layer and adds nothing for a layer that was never drawn", () => {
    const { fake, map } = mapa();
    dibujarCapaAnalisisSala(map, "concentracion", undefined);
    expect(fake.sources.size).toBe(0);
    dibujarCapaAnalisisSala(map, "concentracion", { capa: "concentracion", datos: { type: "FeatureCollection", features: [{ type: "Feature", geometry: poligono as GeoJSON.Polygon, properties: { z: -2, p: 0.03 } }] } });
    expect(fake.sources.get("analisis-concentracion").data.features).toHaveLength(1);
    dibujarCapaAnalisisSala(map, "concentracion", undefined);
    expect(fake.sources.get("analisis-concentracion").data.features).toHaveLength(0);
  });

  it("the detailed «diferencia» view uses the shared paint and the next minute view reinstalls the Sala fill", () => {
    const { fake, map } = mapa();
    const datos = { type: "FeatureCollection", features: [hexagono(12)] } as GeoJSON.FeatureCollection;
    dibujarCapaAnalisisSala(map, "accesibilidad", { capa: "accesibilidad", datos, modo: "diferencia" });
    expect(JSON.stringify(fake.getLayer("analisis-accesibilidad-fill").paint["fill-color"])).not.toContain("bandaSala");
    dibujarCapaAnalisisSala(map, "accesibilidad", { capa: "accesibilidad", datos, resumen: { serviciosEnRed: 1 } });
    expect(JSON.stringify(fake.getLayer("analisis-accesibilidad-fill").paint["fill-color"])).toContain("bandaSala");
    expect(fake.sources.get("analisis-accesibilidad").data.features[0].properties.bandaSala).toBe("de10a15");
  });

  it("keeps analysis layers below the first operational layer in a fixed order", () => {
    const { fake, map } = mapa();
    fake.addLayer({ id: "sala-restricciones-line" });
    fake.addLayer({ id: "sala-incidentes-simbolos-icono" });
    for (const id of [...CAPAS_SERVICIOS_SALA, "analisis-susceptibilidad-line", "analisis-concentracion-fill", "analisis-accesibilidad-outline", "analisis-accesibilidad-fill"]) fake.addLayer({ id });
    ordenarCapasAnalisisSala(map);
    expect([...fake.layers.keys()]).toEqual([
      "analisis-accesibilidad-fill", "analisis-accesibilidad-outline", "analisis-concentracion-fill", "analisis-susceptibilidad-line",
      ...CAPAS_SERVICIOS_SALA, "sala-restricciones-line", "sala-incidentes-simbolos-icono",
    ]);
    const movidas = (fake as unknown as { moveLayer: ReturnType<typeof vi.fn> }).moveLayer.mock.calls.length;
    ordenarCapasAnalisisSala(map);
    expect((fake as unknown as { moveLayer: ReturnType<typeof vi.fn> }).moveLayer.mock.calls.length).toBe(movidas);
  });
});
