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
  | (Comun & { resultado: "Ruta"; ruta: RutaDibujada; sinCoberturaIncidentes?: boolean; coberturaParcial?: boolean; puntoFuera?: "origen" | "destino" })
  | (Comun & { resultado: "SinRuta" })
  | (Comun & { resultado: "FueraDeRed"; punto: "origen" | "destino"; nearestCm: number | null });

interface RutaApi {
  motor: "osrm" | "grafo";
  resultado: "Ruta" | "SinRuta" | "FueraDeRed";
  fechaInstantaneaOsm: string | null;
  ruta: { geometria: GeoJSON.LineString; distanciaM: number; duracionS: number } | null;
  sinCoberturaIncidentes?: boolean;
  coberturaParcial?: boolean;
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
  // Unified graph-first routing: always compute with the Rust alerta-core road graph inside coverage so every user
  // avoids every validated restriction; only fall back to OSRM when origin or destination is outside graph coverage.
  const origen = { lat: desde.lat, lon: desde.lon };
  const destino = { lat: hasta.lat, lon: hasta.lon };
  const response = await alertaFetch("/api/rutas", { method: "POST", body: JSON.stringify({ origen, destino, canal: "Web" }), signal });
  if (response.status === 401) throw new Error("Tu sesión venció. Ingresá con Google de nuevo para pedir rutas.");
  if (response.status === 429) throw await problem(response, "Pediste muchas rutas seguidas. Esperá un minuto y probá de nuevo.");
  if (!response.ok) throw await problem(response, fallo);
  const data = ((await response.json()) as { data: RutaApi }).data;
  const comun: Comun = { motor: data.motor, fechaInstantaneaOsm: data.fechaInstantaneaOsm ?? null, osrmRespondio: true };
  if (data.resultado === "FueraDeRed") {
    const osrm = await rutaOsrm(origen, destino, signal);
    const punto = data.punto === "destino" ? "destino" : "origen";
    if (!osrm) {
      return { ...comun, osrmRespondio: false, resultado: "FueraDeRed", punto, nearestCm: data.nearest_cm ?? null };
    }
    // Re-send OSRM geometry so the API stitches a Rust alerta-core detour for the portion entering Santa Cruz.
    try {
      const retry = await alertaFetch("/api/rutas", {
        method: "POST",
        body: JSON.stringify({ origen, destino, osrm: osrm.geometria, canal: "Web", preferirGrafo: true }),
        signal,
      });
      if (retry.ok) {
        const data2 = ((await retry.json()) as { data: RutaApi }).data;
        const fecha = data2.fechaInstantaneaOsm ?? comun.fechaInstantaneaOsm;
        const punto2 = data2.punto === "destino" ? "destino" : data2.punto === "origen" ? "origen" : punto;
        if (data2.resultado === "SinRuta") return { motor: "grafo", fechaInstantaneaOsm: fecha, osrmRespondio: true, resultado: "SinRuta" };
        if (data2.resultado === "Ruta" && data2.motor === "grafo" && data2.ruta) {
          return {
            motor: "grafo",
            fechaInstantaneaOsm: fecha,
            osrmRespondio: true,
            resultado: "Ruta",
            ruta: { geometria: data2.ruta.geometria, distanciaM: data2.ruta.distanciaM, duracionS: data2.ruta.duracionS },
            sinCoberturaIncidentes: true,
            coberturaParcial: Boolean(data2.coberturaParcial),
            puntoFuera: punto2,
          };
        }
        return { motor: "osrm", fechaInstantaneaOsm: fecha, osrmRespondio: true, resultado: "Ruta", ruta: osrm, sinCoberturaIncidentes: true, puntoFuera: punto2 };
      }
    } catch (cause) {
      if ((cause as { name?: string })?.name === "AbortError") throw cause;
    }
    return { motor: "osrm", fechaInstantaneaOsm: comun.fechaInstantaneaOsm, osrmRespondio: true, resultado: "Ruta", ruta: osrm, sinCoberturaIncidentes: true, puntoFuera: punto };
  }
  if (data.resultado === "SinRuta") return { ...comun, resultado: "SinRuta" };
  if (data.motor === "grafo" && data.ruta) {
    return { ...comun, resultado: "Ruta", ruta: { geometria: data.ruta.geometria, distanciaM: data.ruta.distanciaM, duracionS: data.ruta.duracionS } };
  }
  const osrm = await rutaOsrm(origen, destino, signal);
  if (!osrm) throw new Error(fallo);
  return data.sinCoberturaIncidentes
    ? { ...comun, motor: "osrm", resultado: "Ruta", ruta: osrm, sinCoberturaIncidentes: true, ...(data.punto ? { puntoFuera: data.punto } : {}) }
    : { ...comun, motor: "osrm", resultado: "Ruta", ruta: osrm };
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
