import { describe, expect, it, vi } from "vitest";
import type { Map as GLMap } from "maplibre-gl";
import { FakeMap } from "@/test/maplibreMock";
import {
  CAPAS_PANEL_SALA,
  CAPA_SALA_CAIDA,
  CAPA_SALA_PULSO,
  CAPA_SALA_SELECCION,
  CAPA_SALA_SIMBOLOS,
  CAPA_TRAMO_RESALTADO,
  PREFIJO_CAPA_PANEL_SALA,
  aplicarVisibilidadCapasSala,
  aplicarVisibilidadSala,
  dibujarIncidentesSimbolosSala,
  dibujarTramoResaltado,
} from "./alertaLayers";
import { idSimbolo } from "./salaSimbolos";

/** Sala map layers of T54 (S29): symbols by incident type, panel layer visibility, hovered segment. */

function mapa() {
  const fake = new FakeMap({});
  const extra = fake as unknown as Record<string, unknown>;
  const imagenes = new Set<string>();
  extra.hasImage = (id: string) => imagenes.has(id);
  extra.addImage = vi.fn((id: string) => { imagenes.add(id); });
  extra.getStyle = () => ({ layers: [...fake.layers.values()].map((l) => ({ id: l.id })) });
  return { fake, map: fake as unknown as GLMap, imagenes };
}

const items = [
  { id: "a", lat: -17.78, lon: -63.18, estado: "Pendiente", tipo: "Calle anegada" },
  { id: "b", lat: -17.77, lon: -63.17, estado: "Validado", tipo: "Canal desbordado" },
  { id: "c", lat: -17.76, lon: -63.16, estado: "Derivado", tipo: "Sumidero tapado" },
  { id: "d", lat: -17.75, lon: -63.15, estado: "Pendiente", tipo: null },
];

describe("dibujarIncidentesSimbolosSala", () => {
  it("registers the icons and draws one symbol per incident with its shape, variant and selection", () => {
    const { fake, map, imagenes } = mapa();
    dibujarIncidentesSimbolosSala(map, items, "b");
    expect(imagenes.size).toBeGreaterThanOrEqual(16);
    const datos = fake.sources.get("sala-incidentes-simbolos").data as GeoJSON.FeatureCollection;
    expect(datos.features.map((f) => f.properties)).toEqual([
      { id: "a", estado: "Pendiente", forma: "circulo", variante: "pendiente", icono: idSimbolo("circulo", "pendiente"), pendiente: true, seleccionado: false },
      { id: "b", estado: "Validado", forma: "rombo", variante: "validado", icono: idSimbolo("rombo", "validado"), pendiente: false, seleccionado: true },
      { id: "c", estado: "Derivado", forma: "cuadrado", variante: "derivado", icono: idSimbolo("cuadrado", "derivado"), pendiente: false, seleccionado: false },
      { id: "d", estado: "Pendiente", forma: "circulo", variante: "pendiente", icono: idSimbolo("circulo", "pendiente"), pendiente: true, seleccionado: false },
    ]);
    expect(datos.features[1].geometry).toEqual({ type: "Point", coordinates: [-63.17, -17.77] });
  });

  it("stacks pulse, selection ring, resting symbols and the dropping symbol, all owned by the reports group", () => {
    const { fake, map } = mapa();
    dibujarIncidentesSimbolosSala(map, items, null);
    const ids = [...fake.layers.keys()].filter((id) => id.startsWith("sala-incidentes-simbolos"));
    expect(ids).toEqual([CAPA_SALA_PULSO, CAPA_SALA_SELECCION, CAPA_SALA_SIMBOLOS, CAPA_SALA_CAIDA]);
    expect(fake.layers.get(CAPA_SALA_PULSO)).toMatchObject({ type: "circle", filter: ["==", ["get", "pendiente"], true] });
    expect(fake.layers.get(CAPA_SALA_SELECCION)).toMatchObject({ type: "circle", filter: ["==", ["get", "seleccionado"], true] });
    expect(fake.layers.get(CAPA_SALA_SIMBOLOS)).toMatchObject({ type: "symbol", layout: { "icon-image": ["get", "icono"], "icon-allow-overlap": true } });
    expect(fake.layers.get(CAPA_SALA_CAIDA)).toMatchObject({ type: "symbol", filter: ["==", ["get", "id"], ""] });
    aplicarVisibilidadSala(map, { incidentes: false, restricciones: true, ordenes: true, ejecuciones: true });
    ids.forEach((id) => expect(fake.setLayoutProperty).toHaveBeenCalledWith(id, "visibility", "none"));
  });

  it("updates the data on the next call without adding layers again", () => {
    const { fake, map } = mapa();
    dibujarIncidentesSimbolosSala(map, items, null);
    const capas = fake.layers.size;
    dibujarIncidentesSimbolosSala(map, items.slice(0, 1), "a");
    expect(fake.layers.size).toBe(capas);
    expect(fake.sources.get("sala-incidentes-simbolos").data.features).toHaveLength(1);
  });
});

describe("panel layers (CapasSala rows)", () => {
  it("lists the artboard rows in order, Sentinel last", () => {
    expect(CAPAS_PANEL_SALA).toEqual(["reportes", "restricciones", "cuadrillas", "servicios", "susceptibilidad", "concentracion", "accesibilidad", "sentinel2", "sentinel1"]);
    expect(PREFIJO_CAPA_PANEL_SALA).toEqual({
      reportes: ["sala-incidentes"],
      restricciones: ["sala-restricciones"],
      cuadrillas: ["sala-cuadrillas"],
      servicios: ["analisis-servicios"],
      susceptibilidad: ["analisis-susceptibilidad"],
      concentracion: ["analisis-concentracion"],
      accesibilidad: ["analisis-accesibilidad"],
      sentinel2: ["sentinel-2"],
      sentinel1: ["sentinel-1"],
    });
  });

  it("shows or hides the layers of each row given; rows not given and other layers are untouched", () => {
    const { fake, map } = mapa();
    ["sala-incidentes-circle", "sala-cuadrillas-circle", "analisis-servicios-circle", "analisis-susceptibilidad-line", "base-roads", "sala-sugeridos-line"].forEach((id) => fake.layers.set(id, { id }));
    aplicarVisibilidadCapasSala(map, { reportes: true, cuadrillas: false, susceptibilidad: true });
    expect(Object.fromEntries(fake.setLayoutProperty.mock.calls.map(([id, , v]) => [id, v]))).toEqual({
      "sala-incidentes-circle": "visible",
      "sala-cuadrillas-circle": "none",
      "analisis-susceptibilidad-line": "visible",
    });
  });

  it("is safe without a loaded style", () => {
    expect(() => aplicarVisibilidadCapasSala(new FakeMap({}) as unknown as GLMap, { reportes: false })).not.toThrow();
  });
});

describe("dibujarTramoResaltado", () => {
  it("highlights the hovered segment and clears it with null", () => {
    const { fake, map } = mapa();
    const linea: GeoJSON.LineString = { type: "LineString", coordinates: [[-63.18, -17.78], [-63.17, -17.77]] };
    dibujarTramoResaltado(map, linea);
    expect(fake.layers.get(CAPA_TRAMO_RESALTADO)).toMatchObject({ type: "line", paint: { "line-color": "#d8f3f8", "line-width": 5, "line-opacity": 0.85 } });
    expect(fake.sources.get("sala-tramo-hover").data.features[0].geometry).toEqual(linea);
    dibujarTramoResaltado(map, null);
    expect(fake.sources.get("sala-tramo-hover").data.features).toHaveLength(0);
  });
});
