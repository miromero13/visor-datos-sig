import type { Map as GLMap } from "maplibre-gl";
import { getAccesibilidadEquipo, getConcentracion, getServiciosPublicos, getSusceptibilidad } from "@/Application/Services/alertaAnalisis";
import type { CapaPanelSala } from "@/Infrastructure/Maps/alertaLayers";
import {
  dibujarAccesibilidadHexagonos,
  dibujarConcentracionGi,
  dibujarServiciosEmergencia,
  dibujarSusceptibilidadTramos,
} from "@/Infrastructure/Maps/analisisLayers";

/**
 * Analysis layers switched on from the Sala «Capas» panel (T54, S29 item 11, D3), with the existing team/public loaders
 * and the same drawers as the Análisis tab: services (`/api/public/servicios`), susceptibility of the visible map, Gi*
 * concentration of the last 30 days (the Análisis default), and accessibility to hospitals of the current scenario.
 */
export type CapaAnalisisSala = Extract<CapaPanelSala, "servicios" | "susceptibilidad" | "concentracion" | "accesibilidad">;
const CAPAS_ANALISIS: readonly CapaAnalisisSala[] = ["servicios", "susceptibilidad", "concentracion", "accesibilidad"];
export const esCapaAnalisisSala = (capa: string): capa is CapaAnalisisSala => (CAPAS_ANALISIS as readonly string[]).includes(capa);

/** Window of the Gi* concentration layer. */
export const DIAS_CONCENTRACION = 30;
/** Service whose accessibility the layer shows (design 01: «Accesibilidad a hospitales»). */
export const SERVICIO_ACCESIBILIDAD = "Hospital";

type Bbox = [number, number, number, number];
const bboxDe = (map: GLMap): Bbox | undefined => {
  if (typeof map.getBounds !== "function") return undefined;
  const b = map.getBounds();
  return [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()];
};

/** Loads and draws an analysis layer; resolves with the API's own note for the legend. Rejects with the API message. */
export async function cargarCapaAnalisisSala(map: GLMap, capa: CapaAnalisisSala, opciones: { ahora?: Date } = {}): Promise<{ nota: string | null }> {
  const ahora = opciones.ahora ?? new Date();
  if (capa === "servicios") {
    const r = await getServiciosPublicos();
    dibujarServiciosEmergencia(map, r.items);
    const fuente = [r.fuente, r.fecha].filter(Boolean).join(" · ");
    return { nota: r.nota ?? (fuente ? `Fuente: ${fuente}` : null) };
  }
  if (capa === "susceptibilidad") {
    const bbox = bboxDe(map);
    if (!bbox) return { nota: null };
    const r = await getSusceptibilidad(bbox);
    dibujarSusceptibilidadTramos(map, r.tramos);
    return { nota: r.nota || null };
  }
  if (capa === "concentracion") {
    const desde = new Date(ahora.getTime() - DIAS_CONCENTRACION * 86_400_000);
    const r = await getConcentracion({ desde: desde.toISOString(), hasta: ahora.toISOString() });
    dibujarConcentracionGi(map, r.zonas);
    return { nota: r.aviso || r.nota || null };
  }
  const r = await getAccesibilidadEquipo("Actual", SERVICIO_ACCESIBILIDAD, bboxDe(map));
  dibujarAccesibilidadHexagonos(map, r.hexagonos, "minutos");
  return { nota: r.umbral?.nota || null };
}

/** Clears an analysis layer (when its row is switched off). */
export function limpiarCapaAnalisisSala(map: GLMap, capa: CapaAnalisisSala): void {
  if (capa === "servicios") dibujarServiciosEmergencia(map, null);
  else if (capa === "susceptibilidad") dibujarSusceptibilidadTramos(map, null);
  else if (capa === "concentracion") dibujarConcentracionGi(map, null);
  else dibujarAccesibilidadHexagonos(map, null, "minutos");
}
