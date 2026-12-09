import type { Map as GLMap, LineLayerSpecification } from "maplibre-gl";
import { COLOR_CATEGORIA, COLOR_SIN_CATEGORIA } from "@/Application/Services/alertaPublic";
import { emptyFeatureCollection, upsertGeoJson } from "./overlays";

/** MapLibre layers of Alerta Cruceña (public map and Sala de situación). */

export const CAPA_INCIDENTES = "alerta-incidentes-circle";
export const CAPA_SALA = "sala-incidentes-circle";

const colorPorCategoria = ["match", ["get", "categoria"], ...Object.entries(COLOR_CATEGORIA).flat(), COLOR_SIN_CATEGORIA] as unknown as string;

interface Puntual { id: string; lat: number; lon: number }
const punto = <T extends Puntual>(item: T, properties: Record<string, unknown>): GeoJSON.Feature => ({
  type: "Feature",
  id: item.id,
  geometry: { type: "Point", coordinates: [item.lon, item.lat] },
  properties: { id: item.id, ...properties },
});

/** Public incidents colored by category; a derived one has a thicker ring. */
export function dibujarIncidentesPublicos(map: GLMap, items: Array<Puntual & { categoria: string | null; estado: string }>, seleccionado: string | null) {
  upsertGeoJson(map, "alerta-incidentes", { type: "FeatureCollection", features: items.map((item) => punto(item, { categoria: item.categoria ?? "", estado: item.estado, seleccionado: item.id === seleccionado })) }, [
    {
      id: CAPA_INCIDENTES,
      type: "circle",
      paint: {
        "circle-radius": ["case", ["get", "seleccionado"], 10, 7] as unknown as number,
        "circle-color": colorPorCategoria,
        "circle-stroke-color": "#ffffff",
        "circle-stroke-width": ["case", ["==", ["get", "estado"], "Derivado"], 3, 1.5] as unknown as number,
      },
    },
  ]);
}

export function dibujarRuta(map: GLMap, geometria: GeoJSON.LineString | null, puntos: Array<{ lat: number; lon: number; rol: "origen" | "destino" }>, color: string) {
  upsertGeoJson(map, "alerta-ruta", geometria ? { type: "FeatureCollection", features: [{ type: "Feature", geometry: geometria, properties: {} }] } : emptyFeatureCollection, [
    { id: "alerta-ruta-casing", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": "#ffffff", "line-width": 8 } },
    { id: "alerta-ruta-line", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": color, "line-width": 5 } },
  ]);
  upsertGeoJson(map, "alerta-ruta-puntos", { type: "FeatureCollection", features: puntos.map((p) => ({ type: "Feature", geometry: { type: "Point", coordinates: [p.lon, p.lat] }, properties: { rol: p.rol } })) }, [
    { id: "alerta-ruta-puntos-circle", type: "circle", paint: { "circle-radius": 7, "circle-color": ["match", ["get", "rol"], "origen", "#0f172a", color] as unknown as string, "circle-stroke-color": "#ffffff", "circle-stroke-width": 2 } },
  ]);
}

/** Team map: pending (amber), validated (cyan), derived (violet). Restrictions are drawn on their segments, not here. */
export function dibujarIncidentesSala(map: GLMap, items: Array<Puntual & { estado: string }>, seleccionado: string | null) {
  upsertGeoJson(map, "sala-incidentes", {
    type: "FeatureCollection",
    features: items.map((item) => punto(item, { estado: item.estado, seleccionado: item.id === seleccionado })),
  }, [
    {
      id: CAPA_SALA,
      type: "circle",
      paint: {
        "circle-radius": ["case", ["get", "seleccionado"], 11, 7] as unknown as number,
        "circle-color": ["match", ["get", "estado"], "Pendiente", "#f5b04a", "Validado", "#5fd4e6", "Derivado", "#b28dff", "#8794a1"] as unknown as string,
        "circle-stroke-color": "#0a0d11",
        "circle-stroke-width": ["case", ["get", "seleccionado"], 3, 1.5] as unknown as number,
      },
    },
  ]);
}

/** Sala tokens for routing restrictions (design 01): a blocked segment is solid red, a penalized one dashed amber. */
export const COLOR_SALA_BLOQUEO = "#ff6b6b";
export const COLOR_SALA_PENALIZACION = "#f59e0b";
/** Segments being proposed: suggested for a pending incident (dashed) or picked to re-map a restriction (solid). */
export const COLOR_SALA_TRAMO_PROPUESTO = "#5fd4e6";

type CapaLinea = Omit<LineLayerSpecification, "source">;
const colorRestriccion = ["match", ["get", "tipo"], "Bloqueo", COLOR_SALA_BLOQUEO, COLOR_SALA_PENALIZACION] as unknown as string;

/** Active restrictions on their segments (`GET /api/restricciones/vigentes?geometria=1`); ones without geometry are skipped. */
export function dibujarRestriccionesSala(map: GLMap, restricciones: Array<{ idTramo: number; tipo: string; geometria?: GeoJSON.LineString | null }>) {
  upsertGeoJson(map, "sala-restricciones", {
    type: "FeatureCollection",
    features: restricciones.flatMap((r): GeoJSON.Feature[] => (r.geometria ? [{ type: "Feature", geometry: r.geometria, properties: { idTramo: r.idTramo, tipo: r.tipo } }] : [])),
  }, [
    { id: "sala-restricciones-casing", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": "#0a0d11", "line-width": 8 } },
    { id: "sala-restricciones-line", type: "line", filter: ["==", ["get", "tipo"], "Bloqueo"], layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": colorRestriccion, "line-width": 5 } } as CapaLinea,
    { id: "sala-restricciones-penalizadas-line", type: "line", filter: ["==", ["get", "tipo"], "Penalizacion"], layout: { "line-join": "round" }, paint: { "line-color": colorRestriccion, "line-width": 5, "line-dasharray": [2, 1.2] } } as CapaLinea,
  ]);
}

/** Proposed segments: `sugeridos` (dashed) for the open pending incident, `remapeo` (solid) picked to re-map a restriction. */
export function dibujarTramosPropuestos(map: GLMap, capa: "sugeridos" | "remapeo", tramos: GeoJSON.FeatureCollection | null) {
  const id = `sala-${capa}`;
  upsertGeoJson(map, id, tramos ?? emptyFeatureCollection, [
    {
      id: `${id}-line`,
      type: "line",
      layout: { "line-join": "round", ...(capa === "remapeo" ? { "line-cap": "round" as const } : {}) },
      paint: capa === "remapeo"
        ? { "line-color": COLOR_SALA_TRAMO_PROPUESTO, "line-width": 7 }
        : { "line-color": COLOR_SALA_TRAMO_PROPUESTO, "line-width": 4, "line-dasharray": [1, 1] },
    },
  ]);
}
