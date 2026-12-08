import type { ExpressionSpecification, Map as GLMap, GeoJSONSource } from "maplibre-gl";
import type { Feature, Layer, LayerId } from "@/Application/Services/layers";
export { geometryBounds } from "@/Infrastructure/Maps/overlays";

export interface MapCamera { longitude: number; latitude: number; zoom: number }
export type MapCollections = Partial<Record<LayerId, GeoJSON.FeatureCollection>>;
export const emptyCollection: GeoJSON.FeatureCollection = { type: "FeatureCollection", features: [] };
const order: LayerId[] = ["Vias", "Manzanas", "Lotes", "CodigosFijos"];
const parts = ["fill", "line", "points"] as const;

function colorFor(id: LayerId, palette: Record<string, string>): string | ExpressionSpecification {
  return id === "CodigosFijos"
    ? ["match", ["to-number", ["get", "Estado"], -1], 1, palette["state-1"] ?? "#16a34a", 2, palette["state-2"] ?? "#f97316", 3, palette["state-3"] ?? "#dc2626", 4, palette["state-4"] ?? "#8b5cf6", 5, palette["state-5"] ?? "#6b7280", palette["state-unknown"] ?? "#64748b"]
    : palette[id] ?? "#0ea5e9";
}
function updateSource(map: GLMap, id: string, data: GeoJSON.FeatureCollection) {
  const source = map.getSource(id) as GeoJSONSource | undefined;
  if (source) source.setData(data);
  else map.addSource(id, { type: "geojson", data });
}
function addGeometryLayers(map: GLMap, id: string, color: string | ExpressionSpecification, selected = false) {
  if (!map.getLayer(`${id}-fill`)) {
    map.addLayer({ id: `${id}-fill`, type: "fill", source: id, filter: ["==", ["geometry-type"], "Polygon"], paint: { "fill-color": color, "fill-opacity": selected ? 0.4 : 0.22 } });
    map.addLayer({ id: `${id}-line`, type: "line", source: id, filter: ["!=", ["geometry-type"], "Point"], paint: { "line-color": color, "line-width": selected ? 3 : id === "Vias" ? 2 : 1 } });
    map.addLayer({ id: `${id}-points`, type: "circle", source: id, filter: ["==", ["geometry-type"], "Point"], paint: { "circle-color": color, "circle-radius": selected ? 8 : 4, "circle-opacity": selected ? 0.5 : 0.9, "circle-stroke-color": color, "circle-stroke-width": selected ? 3 : 1 } });
  }
  map.setPaintProperty(`${id}-fill`, "fill-color", color);
  map.setPaintProperty(`${id}-line`, "line-color", color);
  map.setPaintProperty(`${id}-points`, "circle-color", color);
  map.setPaintProperty(`${id}-points`, "circle-stroke-color", color);
}
/** Draws the SIG layers and the current selection over the base map (2D and 3D share it). */
export function syncMap3dLayers(map: GLMap, layers: Layer[], data: MapCollections, palette: Record<string, string>, selected: { layer: Layer; feature: Feature } | null) {
  for (const id of order) {
    updateSource(map, id, data[id] ?? emptyCollection);
    addGeometryLayers(map, id, colorFor(id, palette));
    for (const part of parts) map.setLayoutProperty(`${id}-${part}`, "visibility", layers.some((layer) => layer.id === id) ? "visible" : "none");
  }
  updateSource(map, "selection", selected?.feature.geometry ? { type: "FeatureCollection", features: [{ ...selected.feature, geometry: selected.feature.geometry }] } : emptyCollection);
  addGeometryLayers(map, "selection", selected ? colorFor(selected.layer.id, palette) : "#16a34a", true);
}
