import type { Map as GLMap } from "maplibre-gl";
import { getAccesibilidadEquipo, getConcentracion, getSusceptibilidad } from "@/Application/Services/alertaAnalisis";
import {
  CAPA_ACCESIBILIDAD, dibujarAccesibilidadHexagonos, dibujarCoberturaHexagonos, type ModoAccesibilidad,
} from "@/Infrastructure/Maps/analisisLayers";
import { CAPAS_SERVICIOS_SALA, dibujarAccesibilidadSala, dibujarConcentracionSala, dibujarSusceptibilidadSala } from "@/Infrastructure/Maps/salaCapasAnalisis";

export const CAPAS_ANALISIS_RAPIDO = ["accesibilidad", "concentracion", "susceptibilidad"] as const;
export type CapaAnalisisRapido = (typeof CAPAS_ANALISIS_RAPIDO)[number];
export const esCapaAnalisisRapido = (capa: string): capa is CapaAnalisisRapido => (CAPAS_ANALISIS_RAPIDO as readonly string[]).includes(capa);
export type DibujoAnalisisSala = {
  capa: CapaAnalisisRapido | "cobertura";
  datos: GeoJSON.FeatureCollection;
  modo?: ModoAccesibilidad;
  resumen?: { serviciosEnRed: number } | null;
};

/** The quick switch shows the current scenario, to hospitals, and 30 days of Gi*. */
export const SERVICIO_ACCESIBILIDAD = "Hospital";
const DIAS_CONCENTRACION = 30;

/** Keep the API payload independent of the current MapLibre style or the lifetime of the switch. */
export async function cargarCapaAnalisisSala(map: GLMap, capa: CapaAnalisisRapido, ahora = new Date()): Promise<{ dibujo?: DibujoAnalisisSala; nota: string | null }> {
  const b = map.getBounds?.();
  const bbox = b ? [b.getWest(), b.getSouth(), b.getEast(), b.getNorth()] as const : undefined;
  if (capa === "susceptibilidad") {
    if (!bbox) return { nota: null };
    const r = await getSusceptibilidad([...bbox]);
    return { dibujo: { capa, datos: r.tramos }, nota: r.nota || null };
  }
  if (capa === "concentracion") {
    const desde = new Date(ahora.getTime() - DIAS_CONCENTRACION * 86_400_000);
    const r = await getConcentracion({ desde: desde.toISOString(), hasta: ahora.toISOString() });
    return { dibujo: { capa, datos: r.zonas }, nota: r.aviso || r.nota || null };
  }
  const r = await getAccesibilidadEquipo("Actual", SERVICIO_ACCESIBILIDAD, bbox ? [...bbox] : undefined);
  return { dibujo: { capa, datos: r.hexagonos, resumen: r.resumen }, nota: r.umbral?.nota || null };
}

/** Only the detailed comparison tool uses legacy difference paint; the next minute view reinstalls its fill. */
const mapasEnDiferencia = new WeakSet<GLMap>();
export function dibujarCapaAnalisisSala(map: GLMap, capa: DibujoAnalisisSala["capa"], dibujo?: DibujoAnalisisSala) {
  const datos = dibujo?.datos ?? null;
  if (!datos && !map.getSource(capa === "cobertura" ? "analisis-cobertura-hex" : `analisis-${capa}`)) return;
  if (capa === "cobertura") return dibujarCoberturaHexagonos(map, datos);
  if (capa === "susceptibilidad") return dibujarSusceptibilidadSala(map, datos);
  if (capa === "concentracion") return dibujarConcentracionSala(map, datos);
  if (dibujo?.modo === "diferencia") {
    mapasEnDiferencia.add(map);
    return dibujarAccesibilidadHexagonos(map, datos, "diferencia");
  }
  if (mapasEnDiferencia.delete(map) && map.getLayer(CAPA_ACCESIBILIDAD)) map.removeLayer(CAPA_ACCESIBILIDAD);
  return dibujarAccesibilidadSala(map, datos, dibujo?.resumen);
}

/** `isStyleLoaded()` also waits for tiles, so use the presence of the style document. */
export const estiloSalaDisponible = (map: GLMap) => !map.getStyle || Boolean(map.getStyle());

/** Keep analytical fills and symbols below operational overlays, in a stable order independent of fetch order. */
export function ordenarCapasAnalisisSala(map: GLMap) {
  const orden = map.getLayersOrder?.();
  if (!orden) return;
  const operativa = orden.find((id) => id.startsWith("sala-"));
  if (!operativa) return;
  const analiticas = ["analisis-accesibilidad", "analisis-cobertura", "analisis-concentracion", "analisis-susceptibilidad"]
    .flatMap((prefijo) => orden.filter((id) => id.startsWith(prefijo)));
  // A mode change can recreate the accessibility fill after its outline.
  const contorno = analiticas.indexOf("analisis-accesibilidad-outline");
  const relleno = analiticas.indexOf(CAPA_ACCESIBILIDAD);
  if (contorno >= 0 && relleno > contorno) {
    analiticas.splice(relleno, 1);
    analiticas.splice(contorno, 0, CAPA_ACCESIBILIDAD);
  }
  analiticas.push(...CAPAS_SERVICIOS_SALA.filter((id) => orden.includes(id)));
  const inicio = orden.indexOf(operativa) - analiticas.length;
  if (inicio >= 0 && analiticas.every((id, i) => orden[inicio + i] === id)) return;
  for (const id of analiticas) map.moveLayer(id, operativa);
}
