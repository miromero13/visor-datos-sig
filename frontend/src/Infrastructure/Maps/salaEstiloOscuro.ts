import type { DataDrivenPropertyValueSpecification } from "@maplibre/maplibre-gl-style-spec";
import type { LayerSpecification, StyleSpecification, TransformStyleFunction } from "maplibre-gl";

// En map-server/styles/dark.json, las avenidas y anillos no tienen capas propias:
// transportation agrupa primary/secondary/tertiary/trunk en «major», y motorway por separado.
const VIAS = new Map([
  ["highway_major_casing", { color: "#343d4a", zoom: 10, grosorMinimo: 4 }],
  ["highway_major_inner", { color: "#596677", zoom: 10, grosorMinimo: 2.8 }],
  ["highway_major_subtle", { color: "#3e4957", zoom: 8, grosorMinimo: 2.3 }],
  ["highway_motorway_casing", { color: "#394653", zoom: 6, grosorMinimo: 4.2 }],
  ["highway_motorway_inner", { color: "#69798c", zoom: 6, grosorMinimo: 2.3 }],
  ["highway_motorway_subtle", { color: "#465363", zoom: 6, grosorMinimo: 1.6 }],
]);
const COLOR_BARRIO = "#e5edf7";

// Conservar la función de cámara legada, su base y sus demás stops. No reinterpretar
// expresiones ni funciones por atributo que pueda traer una revisión futura del estilo.
function ajustarParadaZoom<T>(
  valor: DataDrivenPropertyValueSpecification<T> | undefined, zoom: number, ajustar: (valor: T) => T,
) {
  if (!valor || typeof valor !== "object" || Array.isArray(valor) || "property" in valor || !("stops" in valor)) return valor;
  const i = valor.stops.findIndex(([parada]) => parada === zoom);
  if (i === -1) return valor;
  const actual = valor.stops[i][1];
  const resultado = ajustar(actual);
  if (actual === resultado) return valor;
  const stops = valor.stops.slice();
  stops[i] = [zoom, resultado];
  return { ...valor, stops };
}

function ajustarCapa(capa: LayerSpecification): LayerSpecification {
  if (!("source" in capa) || capa.source !== "openmaptiles" || !capa.paint) return capa;

  if (capa.type === "line" && capa["source-layer"] === "transportation") {
    const ajuste = VIAS.get(capa.id);
    if (!ajuste) return capa;
    const anchoOriginal = capa.paint["line-width"];
    const colorOriginal = capa.paint["line-color"];
    const ancho = ajustarParadaZoom(anchoOriginal, ajuste.zoom, (valor) => valor > 0 ? Math.max(valor, ajuste.grosorMinimo) : valor);
    const color = typeof colorOriginal === "string" ? ajuste.color
      : capa.id === "highway_motorway_inner" ? ajustarParadaZoom(colorOriginal, ajuste.zoom, () => ajuste.color)
        : colorOriginal;
    if (ancho === anchoOriginal && color === colorOriginal) return capa;
    return { ...capa, paint: { ...capa.paint, "line-width": ancho, "line-color": color } };
  }

  if (capa.type !== "symbol" || capa["source-layer"] !== "place") return capa;
  const color = capa.paint["text-color"];
  if (typeof color !== "string") return capa;
  if (capa.id === "place_suburb" && color !== COLOR_BARRIO) {
    return { ...capa, paint: { ...capa.paint, "text-color": COLOR_BARRIO } };
  }
  if (capa.id === "place_other") {
    // place_other también dibuja hamlet e isolated_dwelling: conservar su color original.
    return { ...capa, paint: { ...capa.paint, "text-color": ["match", ["get", "class"], "neighbourhood", COLOR_BARRIO, color] } };
  }
  return capa;
}

/** Ajuste puro e idempotente para el JSON del mapa base oscuro de la Sala, antes de que MapLibre lo cargue. */
export function ajustarEstiloOscuroSala(estilo: StyleSpecification): StyleSpecification {
  // «id» está en el JSON servido pero no forma parte del tipo StyleSpecification.
  if (!("id" in estilo) || estilo.id !== "dark" || estilo.sources.openmaptiles?.type !== "vector") return estilo;
  const layers = estilo.layers.map(ajustarCapa);
  return layers.some((capa, i) => capa !== estilo.layers[i]) ? { ...estilo, layers } : estilo;
}

/**
 * `transformStyle` de MapLibre para los mapas de Alerta Cruceña: ajusta el estilo oscuro de maps.devhooh.com en el
 * cliente y deja el claro tal como lo sirve el servidor.
 */
export const transformarEstiloAlerta: TransformStyleFunction = (_previo, siguiente) => ajustarEstiloOscuroSala(siguiente);
