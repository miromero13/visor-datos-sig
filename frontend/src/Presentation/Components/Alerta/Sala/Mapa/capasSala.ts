import type { CapaPanelSala } from "@/Infrastructure/Maps/alertaLayers";

/**
 * Rows of the Sala «Capas del mapa» panel (design 01 `LAYERS`, T54; D3: analysis layers live here). Texts describe the
 * real layers; Sentinel rows only appear for a published scene on maps.devhooh.com (D4), with its real date.
 */
export interface FilaCapaSala { capa: CapaPanelSala; etiqueta: string; descripcion: string }
export type CapaSentinel = "sentinel2" | "sentinel1";
/** A published Sentinel scene (none yet: plan phase 7). */
export interface FuenteSentinel { fecha: string }

export const FILAS_CAPAS_SALA: FilaCapaSala[][] = [
  [
    { capa: "reportes", etiqueta: "Reportes ciudadanos", descripcion: "Pendientes (contorno) y validados (relleno)" },
    { capa: "restricciones", etiqueta: "Restricciones vigentes", descripcion: "Bloqueo y penalización por tramo" },
    { capa: "cuadrillas", etiqueta: "Cuadrillas", descripcion: "Posición GPS en vivo" },
    { capa: "servicios", etiqueta: "Servicios de emergencia", descripcion: "Hospitales, bomberos y otros servicios cargados, con su fuente" },
  ],
  [
    { capa: "susceptibilidad", etiqueta: "Índice de susceptibilidad por tramo", descripcion: "Evaluación multicriterio AHP · es un índice, no una predicción" },
    { capa: "concentracion", etiqueta: "Concentración de reportes (Gi*)", descripcion: "Zonas con concentración significativa · no indica causa" },
    { capa: "accesibilidad", etiqueta: "Accesibilidad a hospitales", descripcion: "Minutos por hexágono con las restricciones vigentes" },
  ],
];

const ETIQUETA_SENTINEL: Record<CapaSentinel, string> = {
  sentinel2: "Sentinel-2 L2A · mosaico",
  sentinel1: "Sentinel-1 GRD · agua detectada",
};

/** Sentinel rows for the configured sources only, Sentinel-2 first like the artboard. */
export function filasSentinel(fuentes: Partial<Record<CapaSentinel, FuenteSentinel>> | undefined): FilaCapaSala[] {
  return (["sentinel2", "sentinel1"] as const).flatMap((capa) => {
    const fuente = fuentes?.[capa];
    return fuente ? [{ capa, etiqueta: ETIQUETA_SENTINEL[capa], descripcion: `Escena ${fuente.fecha} · Contiene datos modificados de Copernicus Sentinel` }] : [];
  });
}

/** Every row label, for the palette «Capas» group (Sentinel only when configured). */
export function etiquetasCapasSala(fuentes?: Partial<Record<CapaSentinel, FuenteSentinel>>): Array<{ capa: CapaPanelSala; etiqueta: string }> {
  return [...FILAS_CAPAS_SALA.flat(), ...filasSentinel(fuentes)].map(({ capa, etiqueta }) => ({ capa, etiqueta }));
}
