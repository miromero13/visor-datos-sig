import type { Map as GLMap } from "maplibre-gl";
import { emptyFeatureCollection, upsertGeoJson } from "./overlays";

/**
 * MapLibre layers for Etapa 9 spatial analysis (accessibility H3 hexagons, emergency services,
 * Getis-Ord Gi* report concentration and AHP flood susceptibility). Reuses `upsertGeoJson`.
 */

export type ModoAccesibilidad = "minutos" | "diferencia";

export const CAPA_ACCESIBILIDAD = "analisis-accesibilidad-fill";
export const CAPA_SERVICIOS = "analisis-servicios-circle";
export const CAPA_CONCENTRACION = "analisis-concentracion-fill";
export const CAPA_SUSCEPTIBILIDAD = "analisis-susceptibilidad-line";

const colorMinutos = [
  "case",
  ["==", ["get", "minutos"], null], "#64748b",
  ["<=", ["get", "minutos"], 5], "#16a34a",
  ["<=", ["get", "minutos"], 10], "#65a30d",
  ["<=", ["get", "minutos"], 15], "#eab308",
  ["<=", ["get", "minutos"], 25], "#f97316",
  "#dc2626",
] as unknown as string;

const colorDiferencia = [
  "case",
  ["==", ["get", "minutos"], null], "#7f1d1d",
  ["==", ["get", "diferenciaMinutos"], null], "#64748b",
  ["<=", ["get", "diferenciaMinutos"], 0], "#cbd5e1",
  ["<=", ["get", "diferenciaMinutos"], 2], "#fde047",
  ["<=", ["get", "diferenciaMinutos"], 5], "#fb923c",
  "#dc2626",
] as unknown as string;

const opacidadDiferencia = [
  "case",
  ["==", ["get", "minutos"], null], 0.65,
  ["==", ["get", "diferenciaMinutos"], null], 0.45,
  ["<=", ["get", "diferenciaMinutos"], 0], 0.2,
  0.6,
] as unknown as number;

/** Draws H3 accessibility hexagons colored by travel minutes or by difference against the base scenario. */
export function dibujarAccesibilidadHexagonos(
  map: GLMap,
  hexagonos: GeoJSON.FeatureCollection | null,
  modo: ModoAccesibilidad = "minutos",
) {
  const fillColor = modo === "diferencia" ? colorDiferencia : colorMinutos;
  const fillOpacity = modo === "diferencia" ? opacidadDiferencia : 0.48;
  upsertGeoJson(map, "analisis-accesibilidad", hexagonos ?? emptyFeatureCollection, [
    {
      id: CAPA_ACCESIBILIDAD,
      type: "fill",
      paint: { "fill-color": fillColor, "fill-opacity": fillOpacity },
    },
    {
      id: "analisis-accesibilidad-outline",
      type: "line",
      paint: { "line-color": "#0f172a", "line-width": 0.6, "line-opacity": 0.3 },
    },
  ]);
  if (map.getLayer(CAPA_ACCESIBILIDAD)) {
    map.setPaintProperty(CAPA_ACCESIBILIDAD, "fill-color", fillColor);
    map.setPaintProperty(CAPA_ACCESIBILIDAD, "fill-opacity", fillOpacity);
  }
}

/** Draws hospitals (crimson) and fire stations (orange) as points. */
export function dibujarServiciosEmergencia(
  map: GLMap,
  servicios: Array<{ id: string; tipo: string; nombre: string; lat: number; lon: number }> | null,
) {
  upsertGeoJson(
    map,
    "analisis-servicios",
    servicios?.length
      ? {
          type: "FeatureCollection",
          features: servicios.map((s) => ({
            type: "Feature",
            id: s.id,
            geometry: { type: "Point", coordinates: [s.lon, s.lat] },
            properties: { id: s.id, tipo: s.tipo, nombre: s.nombre },
          })),
        }
      : emptyFeatureCollection,
    [
      {
        id: CAPA_SERVICIOS,
        type: "circle",
        paint: {
          "circle-radius": 6,
          "circle-color": ["match", ["get", "tipo"], "Hospital", "#e11d48", "#ea580c"] as unknown as string,
          "circle-stroke-color": "#ffffff",
          "circle-stroke-width": 2,
        },
      },
    ],
  );
}

/** Draws statistically significant Gi* concentration cells (`Alta` = red, `Baja` = blue). */
export function dibujarConcentracionGi(map: GLMap, zonas: GeoJSON.FeatureCollection | null) {
  upsertGeoJson(map, "analisis-concentracion", zonas ?? emptyFeatureCollection, [
    {
      id: CAPA_CONCENTRACION,
      type: "fill",
      paint: {
        "fill-color": ["match", ["get", "concentracion"], "Alta", "#ef4444", "#3b82f6"] as unknown as string,
        "fill-opacity": 0.5,
      },
    },
    {
      id: "analisis-concentracion-outline",
      type: "line",
      paint: { "line-color": "#ffffff", "line-width": 1, "line-opacity": 0.5 },
    },
  ]);
}

/** Draws flood-susceptibility road segments colored by AHP class. */
export function dibujarSusceptibilidadTramos(map: GLMap, tramos: GeoJSON.FeatureCollection | null) {
  upsertGeoJson(map, "analisis-susceptibilidad", tramos ?? emptyFeatureCollection, [
    {
      id: CAPA_SUSCEPTIBILIDAD,
      type: "line",
      layout: { "line-cap": "round", "line-join": "round" },
      paint: {
        "line-color": [
          "match",
          ["get", "clase"],
          "Muy baja", "#22c55e",
          "Baja", "#84cc16",
          "Media", "#eab308",
          "Alta", "#f97316",
          "Muy alta", "#dc2626",
          "#94a3b8",
        ] as unknown as string,
        "line-width": 3.5,
      },
    },
  ]);
}
