import { createExpression, validateStyleMin } from "@maplibre/maplibre-gl-style-spec";
import type { LineLayerSpecification, StyleSpecification, SymbolLayerSpecification } from "maplibre-gl";
import { describe, expect, it } from "vitest";
// @ts-expect-error Node built-ins are available in Vitest's Node environment.
import { readFileSync } from "node:fs";
import { ajustarEstiloOscuroSala } from "./salaEstiloOscuro";

// Read at runtime, not imported: map-server/ is outside the frontend Docker build context, and `tsc -b`
// (part of `npm run build`) type-checks test files too, so a static import breaks the production image.
declare const process: { cwd(): string };
const plantilla = (nombre: string): unknown =>
  JSON.parse(readFileSync(`${process.cwd()}/../map-server/styles/${nombre}.json`, "utf8"));
const plantillaClara = plantilla("bright");
const plantillaOscura = plantilla("dark");

// Ejercita los IDs, filtros, capas y stops reales de las plantillas. render-config.sh solo sustituye la URL.
function renderizar(base: unknown) {
  return JSON.parse(JSON.stringify(base).replaceAll("{{MAP_BASE_URL}}", "https://maps.devhooh.com")) as StyleSpecification;
}

function via(estilo: StyleSpecification, id: string) {
  return estilo.layers.find((capa): capa is LineLayerSpecification => capa.id === id && capa.type === "line")!;
}

function lugar(estilo: StyleSpecification, id: string) {
  return estilo.layers.find((capa): capa is SymbolLayerSpecification => capa.id === id && capa.type === "symbol")!;
}

const vias = [
  { id: "highway_major_casing", clase: ["in", "class", "primary", "secondary", "tertiary", "trunk"], color: "#343d4a", grosor: { base: 1.3, stops: [[10, 4], [20, 23]] } },
  { id: "highway_major_inner", clase: ["in", "class", "primary", "secondary", "tertiary", "trunk"], color: "#596677", grosor: { base: 1.3, stops: [[10, 2.8], [20, 20]] } },
  { id: "highway_major_subtle", clase: ["in", "class", "primary", "secondary", "tertiary", "trunk"], color: "#3e4957", grosor: { stops: [[6, 0], [8, 2.3]] } },
  { id: "highway_motorway_casing", clase: ["==", "class", "motorway"], color: "#394653", grosor: { base: 1.4, stops: [[5.8, 0], [6, 4.2], [20, 40]] } },
  { id: "highway_motorway_inner", clase: ["==", "class", "motorway"], color: { base: 1, stops: [[5.8, "hsla(0, 0%, 85%, 0.53)"], [6, "#69798c"]] }, grosor: { base: 1.4, stops: [[4, 2], [6, 2.3], [20, 30]] } },
  { id: "highway_motorway_subtle", clase: ["==", "class", "motorway"], color: "#465363", grosor: { base: 1.4, stops: [[4, 2], [6, 1.6]] } },
];

describe("estilo oscuro de la Sala (D6)", () => {
  it.each(vias)("destaca $id sin reordenar ni cambiar su filtro, rango de zoom o interpolación", ({ id, clase, color, grosor }) => {
    const estilo = renderizar(plantillaOscura);
    const original = via(estilo, id);
    expect(original.source).toBe("openmaptiles");
    expect(original["source-layer"]).toBe("transportation");
    expect(original.filter).toEqual(["all", ["==", "$type", "LineString"], clase]);

    expect(via(ajustarEstiloOscuroSala(estilo), id)).toEqual({
      ...original,
      paint: { ...original.paint, "line-color": color, "line-width": grosor },
    });
  });

  it("aclara solo los suburbios y los neighbourhood de la capa mixta de lugares", () => {
    const estilo = renderizar(plantillaOscura);
    const ajustado = ajustarEstiloOscuroSala(estilo);
    const suburb = lugar(estilo, "place_suburb");
    const otros = lugar(estilo, "place_other");
    expect(suburb["source-layer"]).toBe("place");
    expect(otros["source-layer"]).toBe("place");
    expect(suburb.filter).toEqual(["all", ["==", "$type", "Point"], ["==", "class", "suburb"]]);
    expect(otros.filter).toEqual(["all", ["==", "$type", "Point"], ["in", "class", "hamlet", "isolated_dwelling", "neighbourhood"]]);

    expect(lugar(ajustado, suburb.id)).toEqual({ ...suburb, paint: { ...suburb.paint, "text-color": "#e5edf7" } });
    const capaOtros = lugar(ajustado, otros.id);
    const color = capaOtros.paint?.["text-color"];
    expect(capaOtros).toEqual({ ...otros, paint: { ...otros.paint, "text-color": color } });
    const expresion = createExpression(color, `layers[${ajustado.layers.indexOf(capaOtros)}].paint.text-color`);
    expect(expresion.result).toBe("success");
    if (expresion.result !== "success") throw new Error("La expresión de color de barrios no es válida");
    const colorPara = (clase: string) => expresion.value.evaluate({ zoom: 12 }, { type: "Point", properties: { class: clase } });
    expect(colorPara("neighbourhood")).toBe("#e5edf7");
    expect(colorPara("hamlet")).toBe(otros.paint?.["text-color"]);
    expect(colorPara("isolated_dwelling")).toBe(otros.paint?.["text-color"]);
  });

  it("deja intactos el estilo original, recursos, orden y capas ajenas, y no acumula ajustes", () => {
    const estilo = renderizar(plantillaOscura);
    const original = structuredClone(estilo);
    const ajustado = ajustarEstiloOscuroSala(estilo);
    const { layers, ...global } = estilo;
    const { layers: resultado, ...globalAjustado } = ajustado;
    expect(estilo).toEqual(original);
    expect(globalAjustado).toEqual(global);
    expect(resultado.map(({ id }) => id)).toEqual(layers.map(({ id }) => id));

    const idsAjustados = [...vias.map(({ id }) => id), "place_other", "place_suburb"];
    expect(resultado.filter((capa, i) => capa !== layers[i]).map(({ id }) => id).sort()).toEqual(idsAjustados.sort());
    expect(validateStyleMin(ajustado).map(({ message }) => message)).toEqual([]);
    expect(ajustarEstiloOscuroSala(estilo)).toEqual(ajustado);
    const recargado = structuredClone(ajustado);
    expect(ajustarEstiloOscuroSala(recargado)).toBe(recargado);
  });

  it("no toca el tema claro, un estilo sin base ni capas con mismo ID de otro tipo u origen", () => {
    const claro = renderizar(plantillaClara);
    const vacio: StyleSpecification = { version: 8, sources: {}, layers: [] };
    expect(ajustarEstiloOscuroSala(claro)).toBe(claro);
    expect(ajustarEstiloOscuroSala(vacio)).toBe(vacio);

    const oscuro = renderizar(plantillaOscura);
    const otro = {
      ...oscuro,
      sources: { ...oscuro.sources, operacion: { type: "geojson" as const, data: { type: "FeatureCollection" as const, features: [] } } },
      layers: [
        { ...via(oscuro, "highway_major_casing"), source: "operacion" },
        { ...via(oscuro, "highway_major_inner"), "source-layer": "otra" },
        { ...lugar(oscuro, "place_other"), id: "highway_major_subtle" },
        { ...lugar(oscuro, "place_suburb"), "source-layer": "poi" },
      ],
    };
    expect(ajustarEstiloOscuroSala(otro)).toBe(otro);
  });

  it("mantiene expresiones de zoom/datos no reconocidas en las propiedades modificables", () => {
    const oscuro = renderizar(plantillaOscura);
    const viaConExpresiones: LineLayerSpecification = {
      ...via(oscuro, "highway_major_inner"),
      paint: {
        "line-width": ["interpolate", ["linear"], ["zoom"], 10, 1, 20, 9],
        "line-color": ["match", ["get", "class"], "primary", "#111111", "#090909"],
      },
    };
    const barrioConExpresion: SymbolLayerSpecification = {
      ...lugar(oscuro, "place_other"),
      paint: { "text-color": ["step", ["zoom"], "#757575", 13, "#bbbbbb"] },
    };
    const variante = { ...oscuro, layers: [viaConExpresiones, barrioConExpresion] };
    expect(ajustarEstiloOscuroSala(variante)).toBe(variante);
  });
});
