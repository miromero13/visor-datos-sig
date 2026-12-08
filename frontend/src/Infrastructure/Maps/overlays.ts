import type { GeoJSONSource, LayerSpecification, Map as GLMap, Marker } from "maplibre-gl";

export type MapLibreModule = typeof import("maplibre-gl");
export type LngLatBounds = [[number, number], [number, number]];

export function escapeHtml(value: unknown): string {
  return String(value ?? "").replace(/[&<>"']/g, (char) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[char]!);
}

/** Bounds of any GeoJSON geometry, ignoring invalid coordinates. */
export function geometryBounds(geometry: GeoJSON.Geometry | null | undefined): LngLatBounds | null {
  if (!geometry) return null;
  let west = Infinity, south = Infinity, east = -Infinity, north = -Infinity;
  const visit = (value: unknown) => {
    if (!Array.isArray(value)) return;
    if (typeof value[0] === "number" && typeof value[1] === "number") {
      const [lng, lat] = value;
      if (!Number.isFinite(lng) || !Number.isFinite(lat) || Math.abs(lng) > 180 || Math.abs(lat) > 90) return;
      west = Math.min(west, lng); east = Math.max(east, lng); south = Math.min(south, lat); north = Math.max(north, lat);
    } else value.forEach(visit);
  };
  const walk = (g: GeoJSON.Geometry) => (g.type === "GeometryCollection" ? g.geometries.forEach(walk) : visit(g.coordinates));
  walk(geometry);
  return Number.isFinite(west) ? [[west, south], [east, north]] : null;
}

export function featuresBounds(features: GeoJSON.Feature[]): LngLatBounds | null {
  return geometryBounds({ type: "GeometryCollection", geometries: features.flatMap((feature) => (feature.geometry ? [feature.geometry] : [])) });
}

/** Adds an HTML badge marker (the same markup the Leaflet divIcons used) with an optional popup. */
export function addHtmlMarker(lib: MapLibreModule, map: GLMap, options: { lon: number; lat: number; html: string; popupHtml?: string }): Marker {
  const holder = document.createElement("div");
  holder.innerHTML = options.html;
  const element = (holder.firstElementChild as HTMLElement | null) ?? holder;
  element.style.cursor = "pointer";
  const marker = new lib.Marker({ element }).setLngLat([options.lon, options.lat]);
  if (options.popupHtml) marker.setPopup(new lib.Popup({ offset: 18, maxWidth: "280px" }).setHTML(options.popupHtml));
  return marker.addTo(map);
}

export function openMarkerPopup(marker: Marker | undefined) {
  const popup = marker?.getPopup();
  if (marker && popup && !popup.isOpen()) marker.togglePopup();
}

/** Creates or replaces a GeoJSON source and makes sure its layers exist on top of the base map. */
export function upsertGeoJson(map: GLMap, id: string, data: GeoJSON.FeatureCollection, layers: Array<Omit<LayerSpecification, "source"> & { type: "line" | "fill" | "circle" }>) {
  const source = map.getSource(id) as GeoJSONSource | undefined;
  if (source) source.setData(data);
  else map.addSource(id, { type: "geojson", data });
  for (const layer of layers) if (!map.getLayer(layer.id)) map.addLayer({ ...layer, source: id } as LayerSpecification);
}

export const emptyFeatureCollection: GeoJSON.FeatureCollection = { type: "FeatureCollection", features: [] };
