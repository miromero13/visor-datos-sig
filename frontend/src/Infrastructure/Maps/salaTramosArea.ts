import type { GeoJSONSource, Map as GLMap } from "maplibre-gl";
import { ZOOM_MINIMO_TRAMOS_AREA, zoomTramosAreaHabilitado, type TramoArea, type TramosArea, type VersionTramosArea } from "@/Application/Services/alertaTramosArea";

export const FUENTE_TRAMOS_AREA = "sala-tramos-area-hit-source";
export const CAPA_TRAMOS_AREA = "sala-tramos-area-hit";
const RADIO_PX = 8;
type Pixel = { x: number; y: number };
export interface HitTramoArea extends VersionTramosArea { tramo: TramoArea; distanciaPx: number }

type CapaInstalada = {
  source: GeoJSONSource;
  area: TramosArea;
  version: string;
  porId: Map<number, TramoArea>;
};
const instaladas = new WeakMap<GLMap, CapaInstalada>();

/** Install/update only the Sala hit overlay with complete data. Pass null on loading/error/teardown.
 * Reapply on style.load after a style replacement. No listeners or changes to other layers.
 */
export function actualizarCapaTramosArea(map: GLMap, area: TramosArea | null): void {
  const anterior = instaladas.get(map);
  let source = map.getSource<GeoJSONSource>(FUENTE_TRAMOS_AREA);
  const capa = map.getLayer(CAPA_TRAMOS_AREA);
  if (!area) {
    instaladas.delete(map);
    if (anterior && anterior.source === source) {
      if (capa) map.removeLayer(CAPA_TRAMOS_AREA);
      map.removeSource(FUENTE_TRAMOS_AREA);
    }
    return;
  }

  if (source && anterior?.source !== source) return; // don't take ownership of someone else's source
  if (capa && !source) return;
  // A style can accept new layers at style.load, even while isStyleLoaded() still waits on tiles.
  if ((!source || !capa) && !map.getStyle()) return;
  if (capa && anterior?.area === area) return;

  const version = `${area.idInstantanea}:${area.idArchivoGrafo}`;
  const datos: GeoJSON.FeatureCollection<GeoJSON.LineString> = {
    type: "FeatureCollection",
    features: area.features.map(({ id, geometry }) => ({ type: "Feature", id, geometry, properties: { idTramo: id, version } })),
  };

  if (source) {
    void source.setData(datos);
  } else {
    map.addSource(FUENTE_TRAMOS_AREA, { type: "geojson", data: datos, tolerance: 0 });
    source = map.getSource<GeoJSONSource>(FUENTE_TRAMOS_AREA);
    if (!source) return;
  }
  if (!capa) {
    map.addLayer({
      id: CAPA_TRAMOS_AREA, type: "line", source: FUENTE_TRAMOS_AREA,
      minzoom: ZOOM_MINIMO_TRAMOS_AREA, paint: { "line-width": 2, "line-opacity": 0 },
    });
  }
  instaladas.set(map, { source, area, version, porId: new Map(area.features.map((tramo) => [tramo.id, tramo])) });
}

function distanciaAlTramo(map: GLMap, pixel: Pixel, tramo: TramoArea): number {
  let anterior: Pixel | undefined;
  let minimo = Infinity;
  for (const [lon, lat] of tramo.geometry.coordinates) {
    const punto = map.project([lon, lat]);
    if (anterior) {
      const dx = punto.x - anterior.x, dy = punto.y - anterior.y;
      const largo2 = dx * dx + dy * dy;
      const t = largo2 === 0 ? 0 : Math.max(0, Math.min(1, ((pixel.x - anterior.x) * dx + (pixel.y - anterior.y) * dy) / largo2));
      minimo = Math.min(minimo, Math.hypot(pixel.x - anterior.x - t * dx, pixel.y - anterior.y - t * dy));
    }
    anterior = punto;
  }
  return minimo;
}

/** Hits within 8 screen pixels, closest first (IdTramo breaks ties). Returns all alternatives
 * at a junction/overlap. Uses rendered hits only as candidates and measures the original graph lines.
 */
export function buscarTramosEnPixel(map: GLMap, { x, y }: Pixel): HitTramoArea[] {
  const instalada = instaladas.get(map);
  if (!instalada || !zoomTramosAreaHabilitado(map.getZoom()) || !map.getLayer(CAPA_TRAMOS_AREA)
      || instalada.source !== map.getSource(FUENTE_TRAMOS_AREA) || !Number.isFinite(x) || !Number.isFinite(y)) return [];
  const { area: { idInstantanea, idArchivoGrafo }, version, porId } = instalada;
  const candidatos = map.queryRenderedFeatures([[x - RADIO_PX, y - RADIO_PX], [x + RADIO_PX, y + RADIO_PX]], { layers: [CAPA_TRAMOS_AREA] });
  const vistos = new Set<number>();
  const hits: HitTramoArea[] = [];
  for (const candidato of candidatos) {
    if (candidato.layer.id !== CAPA_TRAMOS_AREA || candidato.properties?.version !== version) continue;
    const id = candidato.properties.idTramo;
    if (typeof id !== "number" || vistos.has(id)) continue;
    const tramo = porId.get(id);
    if (!tramo) continue;
    vistos.add(id);
    const distanciaPx = distanciaAlTramo(map, { x, y }, tramo);
    if (distanciaPx <= RADIO_PX) hits.push({ idInstantanea, idArchivoGrafo, tramo, distanciaPx });
  }
  return hits.sort((a, b) => a.distanciaPx - b.distanciaPx || a.tramo.id - b.tramo.id);
}
