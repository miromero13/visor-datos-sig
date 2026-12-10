import { mapServerUrl } from "@/Infrastructure/Maps/mapServer";
import { alertaFetch, problem } from "./alertaAuth";

/**
 * Hybrid routing from the web (plan §5.2, D40): the browser asks OSRM on the map server (steps 1–2), then confirms the
 * geometry with `POST /api/rutas`; when OSRM fails (429, 502, network) the API is called with only origin and
 * destination (step 4). See `backend/docs/ruteo.md`.
 */

export interface Punto { lat: number; lon: number }
export interface RutaDibujada { geometria: GeoJSON.LineString; distanciaM: number; duracionS: number }
interface Comun { motor: "osrm" | "grafo"; fechaInstantaneaOsm: string | null; osrmRespondio: boolean }
export type ResultadoRuta =
  | (Comun & { resultado: "Ruta"; ruta: RutaDibujada; sinCoberturaIncidentes?: boolean; puntoFuera?: "origen" | "destino" })
  | (Comun & { resultado: "SinRuta" })
  | (Comun & { resultado: "FueraDeRed"; punto: "origen" | "destino"; nearestCm: number | null });

interface RutaApi {
  motor: "osrm" | "grafo";
  resultado: "Ruta" | "SinRuta" | "FueraDeRed";
  fechaInstantaneaOsm: string | null;
  ruta: { geometria: GeoJSON.LineString; distanciaM: number; duracionS: number } | null;
  sinCoberturaIncidentes?: boolean;
  punto?: "origen" | "destino";
  nearest_cm?: number | null;
}

const fallo = "No pudimos calcular la ruta. Volvé a intentar en unos minutos.";

/** OSRM `/route` on the map server; any failure (429, 502, network, no route) returns null so the API decides. */
export async function rutaOsrm(origen: Punto, destino: Punto, signal?: AbortSignal): Promise<RutaDibujada | null> {
  const url = `${mapServerUrl()}/osrm/route/v1/driving/${origen.lon},${origen.lat};${destino.lon},${destino.lat}?overview=full&geometries=geojson`;
  try {
    const response = await fetch(url, { signal });
    if (!response.ok) return null;
    const body = (await response.json()) as { code?: string; routes?: Array<{ geometry?: GeoJSON.LineString; distance?: number; duration?: number }> };
    const route = body.routes?.[0];
    if (body.code !== "Ok" || route?.geometry?.type !== "LineString") return null;
    return { geometria: route.geometry, distanciaM: route.distance ?? 0, duracionS: route.duration ?? 0 };
  } catch (cause) {
    if ((cause as { name?: string })?.name === "AbortError") throw cause;
    return null;
  }
}

export async function pedirRuta(desde: Punto, hasta: Punto, signal?: AbortSignal): Promise<ResultadoRuta> {
  // Only coordinates leave the browser: no labels or anything else about the person (D37).
  const origen = { lat: desde.lat, lon: desde.lon };
  const destino = { lat: hasta.lat, lon: hasta.lon };
  const osrm = await rutaOsrm(origen, destino, signal);
  const body = osrm ? { origen, destino, osrm: osrm.geometria, canal: "Web" } : { origen, destino, canal: "Web" };
  const response = await alertaFetch("/api/rutas", { method: "POST", body: JSON.stringify(body), signal });
  if (response.status === 401) throw new Error("Tu sesión venció. Ingresá con Google de nuevo para pedir rutas.");
  if (response.status === 429) throw await problem(response, "Pediste muchas rutas seguidas. Esperá un minuto y probá de nuevo.");
  if (!response.ok) throw await problem(response, fallo);
  const data = ((await response.json()) as { data: RutaApi }).data;
  const comun: Comun = { motor: data.motor, fechaInstantaneaOsm: data.fechaInstantaneaOsm ?? null, osrmRespondio: osrm !== null };
  if (data.resultado === "FueraDeRed") return { ...comun, resultado: "FueraDeRed", punto: data.punto === "destino" ? "destino" : "origen", nearestCm: data.nearest_cm ?? null };
  if (data.resultado === "SinRuta") return { ...comun, resultado: "SinRuta" };
  const ruta = data.motor === "grafo" && data.ruta ? { geometria: data.ruta.geometria, distanciaM: data.ruta.distanciaM, duracionS: data.ruta.duracionS } : osrm;
  if (!ruta) throw new Error(fallo);
  return data.sinCoberturaIncidentes
    ? { ...comun, resultado: "Ruta", ruta, sinCoberturaIncidentes: true, ...(data.punto ? { puntoFuera: data.punto } : {}) }
    : { ...comun, resultado: "Ruta", ruta };
}

const SANTA_CRUZ_OFFSET_MS = -4 * 3600 * 1000; // America/La_Paz, UTC−4 all year
const two = (value: number) => String(value).padStart(2, "0");

/** Date of an instant in Santa Cruz (dd/mm/aaaa). */
export function fechaInstantanea(iso: string | null | undefined): string | null {
  if (!iso) return null;
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return null;
  const d = new Date(ms + SANTA_CRUZ_OFFSET_MS);
  return `${two(d.getUTCDate())}/${two(d.getUTCMonth() + 1)}/${d.getUTCFullYear()}`;
}

/** Date and time of an instant in Santa Cruz (dd/mm/aaaa hh:mm). */
export function fechaHora(iso: string | null | undefined): string | null {
  if (!iso) return null;
  const ms = Date.parse(iso);
  if (!Number.isFinite(ms)) return null;
  const d = new Date(ms + SANTA_CRUZ_OFFSET_MS);
  return `${fechaInstantanea(iso)} ${two(d.getUTCHours())}:${two(d.getUTCMinutes())}`;
}

export function formatoDistancia(metros: number): string {
  return metros < 1000 ? `${Math.round(metros)} m` : `${(metros / 1000).toFixed(1).replace(".", ",")} km`;
}

export function formatoDuracion(segundos: number): string {
  const minutos = Math.max(1, Math.round(segundos / 60));
  return minutos < 60 ? `${minutos} min` : `${Math.floor(minutos / 60)} h ${minutos % 60} min`;
}
