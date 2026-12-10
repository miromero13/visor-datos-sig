import { createExpression, featureFilter, validateStyleMin } from "@maplibre/maplibre-gl-style-spec";
import type { FilterSpecification, GeoJSONSourceSpecification, LayerSpecification, Map as GLMap, StyleSpecification } from "maplibre-gl";
import { describe, expect, it } from "vitest";
import { aplicarVisibilidadCapasSala } from "./alertaLayers";
import {
  CAPAS_SERVICIOS_SALA,
  LEYENDAS_ANALISIS_SALA,
  dibujarAccesibilidadSala,
  dibujarConcentracionSala,
  dibujarServiciosSala,
  dibujarSusceptibilidadSala,
} from "./salaCapasAnalisis";

function mapaDePrueba() {
  const layers: LayerSpecification[] = [];
  const sources: Record<string, GeoJSONSourceSpecification> = {};
  const imagenes = new Map<string, { imagen: { width: number; height: number; data: Uint8Array }; pixelRatio: number }>();
  let altasImagenes = 0;
  const estilo = (): StyleSpecification => ({ version: 8, glyphs: "https://maps.example.test/{fontstack}/{range}.pbf", layers, sources });
  const capa = (id: string) => layers.find((l) => l.id === id);
  const map = {
    getStyle: estilo,
    getLayer: capa,
    addLayer: (layer: LayerSpecification) => layers.push(layer),
    setLayoutProperty: (id: string, _: "visibility", visibility: "visible" | "none") => {
      const layer = capa(id)!;
      layer.layout = { ...layer.layout, visibility };
    },
    getSource: (id: string) => sources[id] && { setData: (data: GeoJSON.FeatureCollection) => { sources[id].data = data; } },
    addSource: (id: string, source: GeoJSONSourceSpecification) => { sources[id] = source; },
    hasImage: (id: string) => imagenes.has(id),
    addImage: (id: string, imagen: { width: number; height: number; data: Uint8Array }, opciones: { pixelRatio: number }) => {
      altasImagenes++;
      imagenes.set(id, { imagen, ...opciones });
    },
  } as unknown as GLMap;
  const features = (id: string) => (sources[id].data as GeoJSON.FeatureCollection).features;
  return { map, capa, features, estilo, imagenes, altasImagenes: () => altasImagenes };
}

const hexagono: GeoJSON.Polygon = { type: "Polygon", coordinates: [[[-63, -17], [-63.01, -17], [-63.02, -17.01], [-63.01, -17.02], [-63, -17.02], [-62.99, -17.01], [-63, -17]]] };
const tramo: GeoJSON.LineString = { type: "LineString", coordinates: [[-63, -17], [-63.01, -17]] };
function coleccion(filas: GeoJSON.GeoJsonProperties[], geometry: GeoJSON.Geometry = hexagono): GeoJSON.FeatureCollection {
  return { type: "FeatureCollection", features: filas.map((properties, id) => ({ type: "Feature", id, properties, geometry })) };
}

function featureEstilo({ geometry, properties }: GeoJSON.Feature) {
  return { type: geometry.type === "GeometryCollection" ? "Unknown" as const : geometry.type, properties: properties ?? {} };
}

function evaluador(expression: unknown) {
  const compilada = createExpression(expression, "estilo Sala");
  if (compilada.result === "error") throw new Error(JSON.stringify(compilada.value));
  return (feature: GeoJSON.Feature) => compilada.value.evaluateWithoutErrorHandling({ zoom: 16 }, featureEstilo(feature));
}

function acepta(filter: FilterSpecification | undefined, feature: GeoJSON.Feature) {
  return featureFilter(filter, "filtro Sala").filter({ zoom: 16 }, featureEstilo(feature));
}

const servicios = [
  { id: "h", tipo: "Hospital", nombre: "Hospital de la prueba", lat: -17, lon: -63 },
  { id: "b", tipo: "Bomberos", nombre: null, lat: -17.1, lon: -63 },
  { id: "c", tipo: "Clinica", nombre: "  ", lat: -17.2, lon: -63 },
];

describe("capas analíticas de Sala", () => {
  it("dibuja una cruz y un ícono de bomberos propios, conserva otros tipos y etiqueta solo nombres reales al acercar", () => {
    const { map, capa, features, imagenes, altasImagenes } = mapaDePrueba();
    expect(dibujarServiciosSala(map, servicios, { Clinica: "#92454a" })).toEqual({ nota: null });
    const [puntos, iconos, nombres] = CAPAS_SERVICIOS_SALA.map(capa);
    if (puntos?.type !== "circle" || iconos?.type !== "symbol" || nombres?.type !== "symbol") throw new Error("Faltan las capas de servicios");
    const filas = features("analisis-servicios");
    expect(filas.map((f) => f.properties?.tipo)).toEqual(["Hospital", "Bomberos", "Clinica"]);
    const pixel = (id: string, x: number, y: number) => {
      const { imagen, pixelRatio } = imagenes.get(id)!;
      const offset = ((imagen.height / 2 + y * pixelRatio) * imagen.width + imagen.width / 2 + x * pixelRatio) * 4;
      return Array.from(imagen.data.slice(offset, offset + 4));
    };
    expect(filas.map((f) => acepta(iconos.filter, f))).toEqual([true, true, false]);
    const ids = filas.slice(0, 2).map(evaluador(iconos.layout?.["icon-image"]));
    expect(imagenes.size).toBe(2);
    expect(ids.every((id) => imagenes.has(id))).toBe(true);
    expect(ids[0]).not.toBe(ids[1]);
    expect(pixel(ids[0], 3, 0)).toEqual(pixel(ids[0], 0, 3));
    expect(pixel(ids[0], 0, 3)).not.toEqual(pixel(ids[0], 3, 3));
    expect(imagenes.get(ids[0])?.imagen.data).not.toEqual(imagenes.get(ids[1])?.imagen.data);
    expect(filas.map((f) => acepta(puntos.filter, f))).toEqual([false, false, true]);
    expect(evaluador(puntos.paint?.["circle-color"])(filas[2])).toBe("#92454a");
    expect(nombres.minzoom).toBe(15);
    expect(nombres.paint?.["text-halo-width"]).toBeGreaterThanOrEqual(1);
    expect(filas.map((f) => acepta(nombres.filter, f))).toEqual([true, false, false]);
    expect(filas.map(evaluador(nombres.layout?.["text-field"]))).toEqual(["Hospital de la prueba", null, null]);
    expect(dibujarServiciosSala(map, null)).toEqual({ nota: "No hay servicios de emergencia para mostrar." });
    expect(features("analisis-servicios")).toEqual([]);
    expect(altasImagenes()).toBe(2);
  });

  it("aplica los cuatro cortes de minutos, conserva los valores y distingue sin ruta de sin dato", () => {
    const { map, capa, features } = mapaDePrueba();
    const valores = [0, 9.99, 10, 14.99, 15, 20, 20.01, null];
    const datos = coleccion([...valores.map((minutos) => ({ minutos, costoMs: minutos === null ? null : minutos * 60_000 })), { minutos: null }, {}, { minutos: -1 }, { minutos: "5" }]);
    expect(dibujarAccesibilidadSala(map, datos, { serviciosEnRed: 1 })).toEqual({ nota: null });
    const llenado = capa("analisis-accesibilidad-fill");
    if (llenado?.type !== "fill") throw new Error("Falta la capa de accesibilidad");
    const filas = features("analisis-accesibilidad");
    expect(filas.slice(0, 8).map((f) => f.properties?.minutos)).toEqual(valores);
    expect(datos.features[0].properties).toEqual({ minutos: 0, costoMs: 0 });
    const entradas = LEYENDAS_ANALISIS_SALA.accesibilidad.entradas;
    expect(entradas.map((e) => e.etiqueta)).toEqual(["<10 min", "10–<15 min", "15–20 min", ">20 min", "Sin ruta", "Sin dato"]);
    expect(new Set(entradas.map((e) => e.color)).size).toBe(6);
    const color = evaluador(llenado.paint?.["fill-color"]);
    expect(filas.map(color)).toEqual([0, 0, 1, 1, 2, 2, 3, 4, 5, 5, 5, 5].map((i) => entradas[i].color));
    const nulo = coleccion([{ minutos: null, costoMs: null }]);
    expect(dibujarAccesibilidadSala(map, nulo, { serviciosEnRed: 0 })).toEqual({ nota: "No hay hospitales conectados a la red para calcular la accesibilidad." });
    expect(color(features("analisis-accesibilidad")[0])).toBe(entradas[5].color);
    expect(dibujarAccesibilidadSala(map, nulo)).toEqual({ nota: "No hay datos de accesibilidad para mostrar." });
    expect(color(features("analisis-accesibilidad")[0])).toBe(entradas[5].color);
    expect(dibujarAccesibilidadSala(map, null)).toEqual({ nota: "No hay datos de accesibilidad para mostrar." });
    expect(features("analisis-accesibilidad")).toEqual([]);
  });

  it("agrupa las cinco clases AHP en tres bandas y no infiere una clase a partir del índice", () => {
    const { map, capa, features } = mapaDePrueba();
    const clases = ["Muy baja", "Baja", "Media", "Alta", "Muy alta", null];
    const datos = coleccion(clases.map((clase, i) => ({ clase, indice: i * 0.125, idTramo: i + 1 })), tramo);
    expect(dibujarSusceptibilidadSala(map, datos)).toEqual({ nota: null });
    const linea = capa("analisis-susceptibilidad-line");
    if (linea?.type !== "line") throw new Error("Falta la capa AHP");
    const filas = features("analisis-susceptibilidad");
    const leyenda = LEYENDAS_ANALISIS_SALA.susceptibilidad;
    expect(leyenda.entradas.map((e) => e.etiqueta)).toEqual(["Bajo", "Medio", "Alto"]);
    expect(leyenda.descripcion).toContain("no es una predicción");
    expect(filas.map((f) => [f.properties?.idTramo, f.properties?.clase, f.properties?.indice])).toEqual(clases.map((c, i) => [i + 1, c, i * 0.125]));
    expect(filas.map((f) => acepta(linea.filter, f))).toEqual([true, true, true, true, true, false]);
    expect(filas.slice(0, 5).map(evaluador(linea.paint?.["line-color"]))).toEqual([0, 0, 1, 2, 2].map((i) => leyenda.entradas[i].color));
    expect(dibujarSusceptibilidadSala(map, coleccion([{ indice: 0.72 }], tramo))).toEqual({ nota: "No hay tramos con clase de susceptibilidad para mostrar." });
    expect(dibujarSusceptibilidadSala(map, null)).toEqual({ nota: "No hay tramos con clase de susceptibilidad para mostrar." });
    expect(features("analisis-susceptibilidad")).toEqual([]);
  });

  it("usa p bilateral para 95 % y 99 %, distingue z negativo y no pinta resultados no significativos o sin evidencia", () => {
    const { map, capa, features } = mapaDePrueba();
    const datos = coleccion([
      { p: 0.009, z: 3, concentracion: "Alta" }, { p: 0.01, z: -2.58, concentracion: "Baja" },
      { p: 0.049, z: 1.97 }, { p: 0.05, z: 1.96 }, { p: 0.15, z: 1.44 },
      { p: null, z: 3 }, { z: 3, concentracion: "Alta" }, { p: "0.01", z: 3 }, { p: -0.01, z: 3 }, { p: 0.01 },
    ]);
    expect(dibujarConcentracionSala(map, datos)).toEqual({ nota: null });
    const llenado = capa("analisis-concentracion-fill");
    const baja = capa("analisis-concentracion-outline-baja");
    if (llenado?.type !== "fill" || baja?.type !== "line") throw new Error("Faltan las capas Gi*");
    const filas = features("analisis-concentracion");
    const leyenda = LEYENDAS_ANALISIS_SALA.concentracion;
    expect(leyenda.entradas.map((e) => e.etiqueta)).toEqual(["95 %", "99 %"]);
    expect(leyenda.descripcion).toContain("No indica causa");
    expect(filas.map((f) => [f.properties?.p, f.properties?.z])).toEqual([[0.009, 3], [0.01, -2.58], [0.049, 1.97]]);
    expect(filas.map(evaluador(llenado.paint?.["fill-color"]))).toEqual([1, 0, 0].map((i) => leyenda.entradas[i].color));
    expect(baja.paint?.["line-dasharray"]).toEqual([2, 1.5]);
    expect(filas.map((f) => acepta(baja.filter, f))).toEqual([false, true, false]);
    expect(dibujarConcentracionSala(map, coleccion([{ z: 3, concentracion: "Alta" }, { p: 0.05, z: 1.96 }]))).toEqual({ nota: "No hay celdas con significancia Gi* al 95 % o 99 % para mostrar." });
    expect(features("analisis-concentracion")).toEqual([]);
  });

  it("genera un estilo MapLibre válido y mantiene la visibilidad independiente al combinar, redibujar y limpiar capas", () => {
    const { map, capa, features, estilo } = mapaDePrueba();
    const acc = coleccion([{ minutos: 10, costoMs: 600_000 }]);
    dibujarServiciosSala(map, servicios);
    dibujarAccesibilidadSala(map, acc);
    dibujarSusceptibilidadSala(map, coleccion([{ clase: "Alta", indice: 0.7 }], tramo));
    dibujarConcentracionSala(map, coleccion([{ p: 0.004, z: 3 }]));
    expect(validateStyleMin(estilo()).map((err) => err.message)).toEqual([]);
    expect(estilo().layers).toHaveLength(9);
    aplicarVisibilidadCapasSala(map, { servicios: false, accesibilidad: false, concentracion: true, susceptibilidad: true });
    dibujarAccesibilidadSala(map, acc);
    dibujarServiciosSala(map, servicios);
    expect(estilo().layers).toHaveLength(9);
    expect(CAPAS_SERVICIOS_SALA.map((id) => capa(id)?.layout?.visibility)).toEqual(["none", "none", "none"]);
    expect(capa("analisis-accesibilidad-fill")?.layout?.visibility).toBe("none");
    expect(capa("analisis-concentracion-outline-baja")?.layout?.visibility).toBe("visible");
    expect(capa("analisis-susceptibilidad-line")?.layout?.visibility).toBe("visible");
    dibujarConcentracionSala(map, null);
    expect(features("analisis-concentracion")).toHaveLength(0);
    expect(features("analisis-accesibilidad")).toHaveLength(1);
    expect(features("analisis-susceptibilidad")).toHaveLength(1);
    expect(features("analisis-servicios")).toHaveLength(3);
  });
});
