import type { Map as GLMap } from "maplibre-gl";
import type { TipoTramo } from "@/Application/Services/escenarios";
import { emptyFeatureCollection, upsertGeoJson } from "./overlays";

/** MapLibre layers of the Mesa de escenarios (design 02): scenario segments, the tapped segment and the route. */

export const COLOR_BLOQUEO = "#c8322b";
export const COLOR_PENALIZACION = "#c77700";
export const COLOR_RUTA = "#1f5fd6";

export interface TramoDibujable { idTramo: number; tipo: TipoTramo; origen: "vigente" | "manual"; geometria: GeoJSON.MultiLineString }

const colorTipo = ["match", ["get", "tipo"], "Bloqueo", COLOR_BLOQUEO, COLOR_PENALIZACION] as unknown as string;

const coleccion = (tramos: TramoDibujable[]): GeoJSON.FeatureCollection => ({
  type: "FeatureCollection",
  features: tramos.map((t) => ({ type: "Feature", geometry: t.geometria, properties: { idTramo: t.idTramo, tipo: t.tipo, origen: t.origen } })),
});

/** Vigente segments are solid, manual ones dashed (one source each); both colored by type. */
export function dibujarTramosEscenario(map: GLMap, tramos: TramoDibujable[]) {
  upsertGeoJson(map, "escenario-tramos", coleccion(tramos.filter((t) => t.origen === "vigente")), [
    { id: "escenario-tramos-casing", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": "#ffffff", "line-width": 9 } },
    { id: "escenario-tramos-line", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": colorTipo, "line-width": 6 } },
  ]);
  upsertGeoJson(map, "escenario-manuales", coleccion(tramos.filter((t) => t.origen === "manual")), [
    { id: "escenario-manuales-casing", type: "line", layout: { "line-join": "round" }, paint: { "line-color": "#ffffff", "line-width": 9 } },
    { id: "escenario-manuales-line", type: "line", layout: { "line-join": "round" }, paint: { "line-color": colorTipo, "line-width": 6, "line-dasharray": [1.5, 1] } },
  ]);
}

/** The segment the last tap snapped to. */
export function dibujarSeleccionTramo(map: GLMap, geometria: GeoJSON.MultiLineString | null) {
  upsertGeoJson(map, "escenario-seleccion", geometria ? { type: "FeatureCollection", features: [{ type: "Feature", geometry: geometria, properties: {} }] } : emptyFeatureCollection, [
    { id: "escenario-seleccion-line", type: "line", layout: { "line-cap": "round", "line-join": "round" }, paint: { "line-color": "#132030", "line-width": 3, "line-opacity": 0.8 } },
  ]);
}
