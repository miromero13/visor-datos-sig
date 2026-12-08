import { mapServerUrl } from "./mapServer";

export interface AddressResult { id: string; label: string; lat: number; lon: number }

/** Plaza 24 de Septiembre, used to bias Photon results to Santa Cruz de la Sierra. */
export const SANTA_CRUZ_CENTER = { lat: -17.7833, lon: -63.1821 };
/** Wait after the last keystroke; keeps each user far below the 20 req/s per IP limit of the map server. */
export const ADDRESS_SEARCH_DEBOUNCE_MS = 400;
export const ADDRESS_SEARCH_MIN_LENGTH = 3;

interface PhotonFeature {
  geometry?: { type?: string; coordinates?: unknown };
  properties?: Record<string, unknown>;
}

const text = (value: unknown) => (typeof value === "string" && value.trim() ? value.trim() : "");

function toResult(feature: PhotonFeature, index: number): AddressResult | null {
  const coordinates = feature.geometry?.coordinates;
  if (!Array.isArray(coordinates)) return null;
  const [lon, lat] = coordinates.map(Number);
  if (!Number.isFinite(lat) || !Number.isFinite(lon) || Math.abs(lat) > 90 || Math.abs(lon) > 180) return null;
  const p = feature.properties ?? {};
  const street = [text(p.street), text(p.housenumber)].filter(Boolean).join(" ");
  const parts = [text(p.name) || street, text(p.district), text(p.city) || text(p.county) || text(p.state)];
  const label = parts.filter((part, position) => part && parts.indexOf(part) === position).join(", ");
  if (!label) return null;
  const osmId = text(p.osm_type) + String(p.osm_id ?? "");
  return { id: osmId || `${index}-${lat},${lon}`, label, lat, lon };
}

async function photon(path: string, params: Record<string, string>, signal?: AbortSignal): Promise<AddressResult[]> {
  const url = new URL(`${mapServerUrl()}/photon/${path}`);
  Object.entries(params).forEach(([key, value]) => url.searchParams.set(key, value));
  const response = await fetch(url.toString(), { signal });
  if (response.status === 429) throw new Error("Demasiadas búsquedas seguidas. Esperá un momento y probá de nuevo.");
  if (!response.ok) throw new Error("No se pudo buscar la dirección. Probá de nuevo en unos segundos.");
  const body = (await response.json()) as { features?: PhotonFeature[] };
  return (body.features ?? []).map(toResult).filter((item): item is AddressResult => item !== null);
}

export async function searchAddresses(query: string, signal?: AbortSignal, limit = 6): Promise<AddressResult[]> {
  const q = query.trim();
  if (!q) return [];
  return photon("api", { q, lat: String(SANTA_CRUZ_CENTER.lat), lon: String(SANTA_CRUZ_CENTER.lon), limit: String(limit) }, signal);
}

export async function reverseGeocode(lat: number, lon: number, signal?: AbortSignal): Promise<AddressResult | null> {
  const [first] = await photon("reverse", { lat: String(lat), lon: String(lon), limit: "1" }, signal);
  return first ?? null;
}
