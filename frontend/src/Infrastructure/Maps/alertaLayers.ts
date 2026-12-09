import type { Map as GLMap } from "maplibre-gl";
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

/** Team map: pending (amber), validated (cyan), derived (violet); a red ring when the type restricts routing. */
export function dibujarIncidentesSala(map: GLMap, items: Array<Puntual & { estado: string; restriccionRuteo: string | null }>, seleccionado: string | null) {
  upsertGeoJson(map, "sala-incidentes", {
    type: "FeatureCollection",
    features: items.map((item) => punto(item, {
      estado: item.estado,
      restringe: item.estado !== "Pendiente" && !!item.restriccionRuteo && item.restriccionRuteo !== "Ninguna",
      penaliza: item.restriccionRuteo === "Penalizacion",
      seleccionado: item.id === seleccionado,
    })),
  }, [
    {
      id: CAPA_SALA,
      type: "circle",
      paint: {
        "circle-radius": ["case", ["get", "seleccionado"], 11, 7] as unknown as number,
        "circle-color": ["match", ["get", "estado"], "Pendiente", "#f5b04a", "Validado", "#5fd4e6", "Derivado", "#b28dff", "#8794a1"] as unknown as string,
        "circle-stroke-color": ["case", ["get", "restringe"], ["case", ["get", "penaliza"], "#f59e0b", "#ff6b6b"], "#0a0d11"] as unknown as string,
        "circle-stroke-width": ["case", ["get", "restringe"], 4, 1.5] as unknown as number,
      },
    },
  ]);
}
