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

/** Crew orders on the Sala map (T23): a ring around the incident of each open order; an observed one needs attention. */
export const CAPA_ORDENES = "sala-ordenes-circle";
export const COLOR_ORDEN_ABIERTA = "#62d69e";
export const COLOR_ORDEN_OBSERVADA = "#ff8a3d";
/** GPS point of a crew execution of the open order. */
export const COLOR_EJECUCION = "#ffffff";

/** Open orders (Asignada, Observada) drawn as a ring at their incident location; orders without incident are skipped. */
export function dibujarOrdenesSala(map: GLMap, ordenes: Array<{ id: string; estado: string; incidente: { id: string; lat: number; lon: number } | null }>, seleccionada: string | null) {
  upsertGeoJson(map, "sala-ordenes", {
    type: "FeatureCollection",
    features: ordenes.flatMap((o): GeoJSON.Feature[] => (o.incidente
      ? [{ type: "Feature", id: o.id, geometry: { type: "Point", coordinates: [o.incidente.lon, o.incidente.lat] }, properties: { id: o.id, estado: o.estado, idIncidente: o.incidente.id, seleccionada: o.id === seleccionada } }]
      : [])),
  }, [
    {
      id: CAPA_ORDENES,
      type: "circle",
      paint: {
        "circle-radius": ["case", ["get", "seleccionada"], 17, 14] as unknown as number,
        "circle-opacity": 0,
        "circle-stroke-color": ["match", ["get", "estado"], "Observada", COLOR_ORDEN_OBSERVADA, COLOR_ORDEN_ABIERTA] as unknown as string,
        "circle-stroke-width": ["match", ["get", "estado"], "Observada", 4, 3] as unknown as number,
      },
    },
  ]);
}

/** GPS points of the executions of the open order detail (on top of everything); empty when no order is open. */
export function dibujarEjecucionesSala(map: GLMap, puntos: Array<{ id: string; lat: number; lon: number }> | null) {
  upsertGeoJson(map, "sala-ejecuciones", {
    type: "FeatureCollection",
    features: (puntos ?? []).map((p) => punto(p, {})),
  }, [
    { id: "sala-ejecuciones-circle", type: "circle", paint: { "circle-radius": 5, "circle-color": COLOR_EJECUCION, "circle-stroke-color": "#0a0d11", "circle-stroke-width": 2 } },
  ]);
}

/** Groups of the Sala «Capas» popover (T41c). Proposed segments (`sala-sugeridos`, `sala-remapeo`) are not a group: they belong to the open validation or re-mapping and stay visible. */
export type GrupoCapaSala = "incidentes" | "restricciones" | "ordenes" | "ejecuciones";

/** Id prefixes of the style layers each group owns (drawn by the `dibujar*Sala` functions above). */
export const PREFIJO_CAPA_SALA: Record<GrupoCapaSala, string[]> = {
  incidentes: ["sala-incidentes"],
  restricciones: ["sala-restricciones"],
  ordenes: ["sala-ordenes"],
  ejecuciones: ["sala-ejecuciones"],
};

/** Shows or hides every existing layer of each group; does nothing for layers not drawn yet or when the style is not loaded. */
export function aplicarVisibilidadSala(map: GLMap, visibles: Record<GrupoCapaSala, boolean>): void {
  const capas = (typeof map.getStyle === "function" ? map.getStyle() : undefined)?.layers ?? [];
  for (const capa of capas) {
    const grupo = (Object.keys(PREFIJO_CAPA_SALA) as GrupoCapaSala[]).find((g) => PREFIJO_CAPA_SALA[g].some((prefijo) => capa.id.startsWith(prefijo)));
    if (grupo) map.setLayoutProperty(capa.id, "visibility", visibles[grupo] ? "visible" : "none");
  }
}
