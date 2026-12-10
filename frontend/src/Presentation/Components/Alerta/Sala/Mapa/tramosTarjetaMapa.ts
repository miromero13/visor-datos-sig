import type { Map as GLMap } from "maplibre-gl";
import type { TramoArea } from "@/Application/Services/alertaTramosArea";
import { COLOR_SALA_TRAMO_PROPUESTO } from "@/Infrastructure/Maps/alertaLayers";
import { emptyFeatureCollection, upsertGeoJson } from "@/Infrastructure/Maps/overlays";
import type { InfoTramo } from "./textoTramo";

/**
 * Segments of the active report card on the Sala map (T65, S31 plan phase 12, design 01): the ones associated with the
 * report (checked) in a solid highlight, the suggestions not checked dashed (the existing `sala-sugeridos` layer).
 */
export const FUENTE_TRAMOS_ELEGIDOS = "sala-tramos-elegidos";
export const CAPA_TRAMOS_ELEGIDOS = "sala-tramos-elegidos-line";

type Coleccion = GeoJSON.FeatureCollection;
const vacia = (): Coleccion => ({ type: "FeatureCollection", features: [] });

/**
 * Splits what the card draws: `marcado: true` is picked (solid); an unpicked suggestion, or a feature without `marcado`
 * (the suggested segments of the full incident detail), is dashed. Unpicked segments added by hand are not drawn.
 */
export function separarTramosTarjeta(coleccion: Coleccion | null): { elegidos: Coleccion; sugeridos: Coleccion } {
  const elegidos = vacia();
  const sugeridos = vacia();
  for (const f of coleccion?.features ?? []) {
    const p = (f.properties ?? {}) as { marcado?: unknown; origen?: unknown };
    if (p.marcado === true) elegidos.features.push(f);
    else if (p.origen === undefined || p.origen === "sugerido") sugeridos.features.push(f);
  }
  return { elegidos, sugeridos };
}

/** Solid line of the segments picked for the active report; null clears it. Call again after every `style.load`. */
export function dibujarTramosElegidos(map: GLMap, tramos: Coleccion | null) {
  upsertGeoJson(map, FUENTE_TRAMOS_ELEGIDOS, tramos ?? emptyFeatureCollection, [
    {
      id: CAPA_TRAMOS_ELEGIDOS,
      type: "line",
      layout: { "line-join": "round", "line-cap": "round" },
      paint: { "line-color": COLOR_SALA_TRAMO_PROPUESTO, "line-width": 6, "line-opacity": 0.95 },
    },
  ]);
}

const texto = (v: unknown) => (typeof v === "string" && v.trim() ? v.trim() : null);

/** Tooltip and card data of a street of the area (T62 metadata, `barrio` of T64c when the API sends it). */
export function infoDeTramoArea(tramo: TramoArea): InfoTramo {
  const p = tramo.properties as TramoArea["properties"] & { barrio?: unknown };
  return {
    idTramo: tramo.id,
    nombre: texto(p.nombre),
    barrio: texto(p.barrio),
    clase: p.clase,
    longitudM: p.longitudM,
    nivelSusceptibilidad: p.nivelSusceptibilidad,
    indiceSusceptibilidad: p.indiceSusceptibilidad,
  };
}
