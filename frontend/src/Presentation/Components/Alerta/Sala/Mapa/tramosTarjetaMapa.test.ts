import { describe, expect, it } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import type { TramoArea } from "@/Application/Services/alertaTramosArea";
import { CAPA_TRAMOS_ELEGIDOS, FUENTE_TRAMOS_ELEGIDOS, dibujarTramosElegidos, infoDeTramoArea, separarTramosTarjeta } from "./tramosTarjetaMapa";

/** T65 (S31, plan phase 12): the card's picked segments solid, the unpicked suggestions dashed; metadata of a hit. */

const linea = (id: number, props: Record<string, unknown>): GeoJSON.Feature<GeoJSON.LineString, { idTramo: number }> => ({
  type: "Feature", id, geometry: { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.79]] }, properties: { idTramo: id, ...props },
});

describe("separarTramosTarjeta", () => {
  it("draws picked segments solid and only the unpicked suggestions dashed", () => {
    const { elegidos, sugeridos } = separarTramosTarjeta({
      type: "FeatureCollection",
      features: [
        linea(1, { marcado: true, origen: "sugerido" }),
        linea(2, { marcado: false, origen: "sugerido" }),
        linea(3, { marcado: true, origen: "mapa" }),
        linea(4, { marcado: false, origen: "mapa" }),
        linea(5, {}),
      ],
    });
    expect(elegidos.features.map((f) => f.id)).toEqual([1, 3]);
    // A segment without `marcado` (the full incident detail) is a suggestion, as before.
    expect(sugeridos.features.map((f) => f.id)).toEqual([2, 5]);
  });

  it("returns empty collections for nothing", () => {
    expect(separarTramosTarjeta(null)).toEqual({ elegidos: { type: "FeatureCollection", features: [] }, sugeridos: { type: "FeatureCollection", features: [] } });
  });
});

describe("dibujarTramosElegidos", () => {
  it("adds one solid line layer once, updates its data and clears it with null", () => {
    const fake = new FakeMap({});
    const map = fake as unknown as GLMap;
    dibujarTramosElegidos(map, { type: "FeatureCollection", features: [linea(1, { marcado: true })] });
    dibujarTramosElegidos(map, { type: "FeatureCollection", features: [linea(1, { marcado: true }), linea(3, { marcado: true })] });
    expect(fake.sources.get(FUENTE_TRAMOS_ELEGIDOS).data.features.map((f: GeoJSON.Feature) => f.id)).toEqual([1, 3]);
    const capa = fake.layers.get(CAPA_TRAMOS_ELEGIDOS);
    expect(capa).toMatchObject({ type: "line", source: FUENTE_TRAMOS_ELEGIDOS });
    expect(capa.paint["line-dasharray"]).toBeUndefined();
    dibujarTramosElegidos(map, null);
    expect(fake.sources.get(FUENTE_TRAMOS_ELEGIDOS).data.features).toEqual([]);
  });
});

describe("infoDeTramoArea", () => {
  it("reads the segment metadata and an optional neighbourhood, null-safe", () => {
    const tramo = {
      type: "Feature", id: 31, geometry: { type: "LineString", coordinates: [[0, 0], [1, 1]] },
      properties: { idTramo: 31, nombre: "Quinto Anillo", clase: "primary", longitudM: 243, nivelSusceptibilidad: "baja", indiceSusceptibilidad: 0.21, barrio: "Malvinas" },
    } as unknown as TramoArea;
    expect(infoDeTramoArea(tramo)).toEqual({ idTramo: 31, nombre: "Quinto Anillo", barrio: "Malvinas", clase: "primary", longitudM: 243, nivelSusceptibilidad: "baja", indiceSusceptibilidad: 0.21 });
    const sinBarrio = { ...tramo, properties: { ...tramo.properties, barrio: 7, nombre: null } } as unknown as TramoArea;
    expect(infoDeTramoArea(sinBarrio)).toMatchObject({ nombre: null, barrio: null });
  });
});
