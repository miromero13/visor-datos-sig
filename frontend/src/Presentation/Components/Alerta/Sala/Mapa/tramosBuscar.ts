import { alertaFetch, problem } from "@/Application/Services/alertaAuth";
import { ApiError } from "@/Application/Services/alertaEquipo";

/**
 * Street search by name (C2 `GET /api/tramos/buscar?q=&lat=&lon=&limite=`, S30; T54) for the palette «Calles» group and
 * the segment tooltip: accent-insensitive, every word must match, nearest first when a point is given. Without a
 * published graph (503) there are no streets to offer, which is not an error for the palette.
 */
export interface TramoEncontrado {
  idTramo: number;
  nombre: string;
  clase: string;
  longitudM: number;
  distanciaM?: number | null;
  geometria: GeoJSON.LineString;
  nivelSusceptibilidad?: "alta" | "media" | "baja" | string | null;
  indiceSusceptibilidad?: number | null;
}

export const BUSCAR_TRAMOS_MIN = 2;
export const BUSCAR_TRAMOS_LIMITE = 8;

export async function buscarTramosPorNombre(consulta: string, cerca?: { lat: number; lon: number }, signal?: AbortSignal, limite = BUSCAR_TRAMOS_LIMITE): Promise<TramoEncontrado[]> {
  const q = consulta.trim();
  if (q.length < BUSCAR_TRAMOS_MIN) return [];
  const params = new URLSearchParams({ q });
  if (cerca) { params.set("lat", String(cerca.lat)); params.set("lon", String(cerca.lon)); }
  params.set("limite", String(limite));
  const response = await alertaFetch(`/api/tramos/buscar?${params}`, { signal });
  if (response.status === 503) return [];
  if (!response.ok) throw new ApiError((await problem(response, "No pudimos buscar calles ahora.")).message, response.status);
  return ((await response.json()) as { data: { items: TramoEncontrado[] } }).data.items ?? [];
}
