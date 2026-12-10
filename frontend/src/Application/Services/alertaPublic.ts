import { apiUrl } from "./auth";

/** Public, read-only data of the Alerta Cruceña map (D24): no session, no cookies. See `backend/docs/incidentes.md`. */

export interface TipoIncidente {
  idTipo: number;
  codigo: string;
  nombre: string;
  restriccionRuteo: "Ninguna" | "Bloqueo" | "Penalizacion" | string;
  vigenciaPorDefectoHoras: number | null;
  vigenciaHastaResolver: boolean;
  muestraAvisoSeguridad: boolean;
  /** T74: the Sala offers «Crear orden de cuadrilla» for this type; older responses may omit it. */
  generaOrdenCuadrilla?: boolean;
}
export interface CategoriaIncidentes { categoria: string; nombre: string; tipos: TipoIncidente[] }
export interface CatalogoIncidentes {
  categorias: CategoriaIncidentes[];
  avisoSeguridad: { texto: string; numerosEmergencia: unknown[]; numerosVerificados: boolean };
}
/** "Derivado a <entidad>" with the official channel of the entity (D27, D28). */
export interface Derivacion {
  idEntidad?: number;
  nombre: string;
  etiqueta: string;
  canalOficialUrl: string | null;
  canalOficialTexto: string | null;
  verificado: boolean;
}
export interface IncidentePublico {
  id: string;
  lon: number;
  lat: number;
  idTipo: number;
  tipo: string | null;
  categoria: string | null;
  estado: string;
  fechaValidacion: string | null;
  vigenteHasta: string | null;
  derivadoA: Derivacion | null;
}
/** minLon, minLat, maxLon, maxLat */
export type Bbox = [number, number, number, number];

interface PublicFeature {
  id: string;
  geometry: { type: string; coordinates: [number, number] };
  properties: Omit<IncidentePublico, "id" | "lon" | "lat">;
}

const round = (value: number) => Number(value.toFixed(6));

export async function getIncidentesPublicos(bbox: Bbox, categoria: string | null, signal?: AbortSignal): Promise<IncidentePublico[]> {
  const params = new URLSearchParams({ bbox: bbox.map(round).join(",") });
  if (categoria) params.set("categoria", categoria);
  const response = await fetch(apiUrl(`/api/public/incidentes?${params}`), { signal });
  if (!response.ok) throw new Error("No pudimos cargar los incidentes. Volvé a intentar en unos segundos.");
  const body = (await response.json()) as { data: { features?: PublicFeature[] } };
  return (body.data.features ?? []).flatMap((feature) => {
    const [lon, lat] = feature.geometry?.coordinates ?? [];
    if (!Number.isFinite(lon) || !Number.isFinite(lat)) return [];
    const p = feature.properties;
    return [{ id: String(feature.id), lon, lat, idTipo: p.idTipo, tipo: p.tipo, categoria: p.categoria, estado: p.estado, fechaValidacion: p.fechaValidacion, vigenteHasta: p.vigenteHasta, derivadoA: p.derivadoA ?? null }];
  });
}

export async function getCatalogo(signal?: AbortSignal): Promise<CatalogoIncidentes> {
  const response = await fetch(apiUrl("/api/public/tipos-incidente"), { signal });
  if (!response.ok) throw new Error("No pudimos cargar las categorías. Volvé a intentar en unos segundos.");
  return ((await response.json()) as { data: CatalogoIncidentes }).data;
}

/** An official channel link only when it is http(s); anything else is not rendered as a link. */
export function enlaceOficial(url: string | null | undefined): string | null {
  if (!url) return null;
  try {
    const parsed = new URL(url);
    return parsed.protocol === "https:" || parsed.protocol === "http:" ? url : null;
  } catch {
    return null;
  }
}

/** Map color of each category (design 01 palette). */
export const COLOR_CATEGORIA: Record<string, string> = {
  AguaDrenaje: "#2f86b3",
  TransitoVias: "#ff6b6b",
  ServiciosLimpieza: "#62d69e",
  Riesgo: "#f5b04a",
};
export const COLOR_SIN_CATEGORIA = "#8794a1";
