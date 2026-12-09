import { alertaFetch, problem } from "./alertaAuth";
import { ApiError, type RestriccionVigente } from "./alertaEquipo";

/**
 * Current road graph and restrictions for alerta-core in the browser (Mesa de escenarios, PT-64; `backend/docs/ruteo.md`):
 * `GET /api/grafo/vigente` (metadata), `GET /api/grafo/vigente/archivo` (bytes, `ETag: "<sha256>"`, 304 with
 * `If-None-Match`) and `GET /api/restricciones/vigentes`. The file is verified with SubtleCrypto before use and cached
 * by sha256 (IndexedDB, `grafoCache.ts`).
 */

export interface GrafoVigente {
  idArchivoGrafo: number;
  idInstantanea: number;
  versionFormato: number;
  versionMotor: string;
  sha256: string;
  tamanoBytes: number;
  fechaInstantaneaOsm: string | null;
  fechaGeneracion: string;
}
export interface RestriccionesVigentes {
  idArchivoGrafo: number;
  idInstantanea: number;
  sha256: string;
  desde: string;
  generadoEn: string;
  restricciones: RestriccionVigente[];
}
export interface CacheGrafo {
  leer(sha256: string): Promise<Uint8Array | null>;
  guardar(sha256: string, bytes: Uint8Array): Promise<void>;
}
export type PasoCarga = "metadatos" | "descarga" | "verificacion";

/** 503: no graph published yet. */
export class GrafoNoDisponible extends Error {}
/** The file does not match its published sha256. */
export class GrafoInvalido extends Error {}

export async function sha256Hex(bytes: Uint8Array): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", bytes as Uint8Array<ArrayBuffer>);
  return Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, "0")).join("");
}

async function leer<T>(path: string): Promise<T> {
  const response = await alertaFetch(path);
  if (response.status === 503) throw new GrafoNoDisponible((await problem(response, "Todavía no hay un grafo vial publicado.")).message);
  if (!response.ok) throw new ApiError((await problem(response)).message, response.status);
  return ((await response.json()) as { data: T }).data;
}

const silencioso = async <T>(accion: () => Promise<T>, otro: T): Promise<T> => {
  try {
    return await accion();
  } catch {
    return otro; // the cache is optional (private mode, quota)
  }
};

async function descargar(meta: GrafoVigente, copia: Uint8Array | null): Promise<{ bytes: Uint8Array; desdeCache: boolean }> {
  const headers: Record<string, string> = copia ? { "If-None-Match": `"${meta.sha256}"` } : {};
  const response = await alertaFetch("/api/grafo/vigente/archivo", { headers, cache: "no-store" });
  if (response.status === 304 && copia) return { bytes: copia, desdeCache: true };
  if (response.status === 503) throw new GrafoNoDisponible((await problem(response, "Todavía no hay un grafo vial publicado.")).message);
  if (!response.ok) throw new ApiError((await problem(response, "No pudimos descargar el grafo vial.")).message, response.status);
  return { bytes: new Uint8Array(await response.arrayBuffer()), desdeCache: false };
}

/** Metadata + verified bytes of the current graph; `desdeCache` when the cached copy was revalidated (304). */
export async function cargarGrafoVigente(cache: CacheGrafo, alAvanzar: (paso: PasoCarga) => void = () => {}): Promise<{ meta: GrafoVigente; bytes: Uint8Array; desdeCache: boolean }> {
  alAvanzar("metadatos");
  const meta = await leer<GrafoVigente>("/api/grafo/vigente");
  const sha = meta.sha256.toLowerCase();
  let copia = await silencioso(() => cache.leer(sha), null);
  alAvanzar("descarga");
  let r = await descargar(meta, copia);
  alAvanzar("verificacion");
  let suma = await sha256Hex(r.bytes);
  if (suma !== sha && r.desdeCache) {
    // Corrupted cached copy: download it again without revalidation.
    copia = null;
    r = await descargar(meta, copia);
    suma = await sha256Hex(r.bytes);
  }
  if (suma !== sha) throw new GrafoInvalido("La suma SHA-256 del grafo descargado no coincide con la publicada. No se carga; recargá la página.");
  if (!r.desdeCache) await silencioso(() => cache.guardar(sha, r.bytes), undefined);
  return { meta, bytes: r.bytes, desdeCache: r.desdeCache };
}

export async function cargarRestriccionesVigentes(): Promise<RestriccionesVigentes> {
  const response = await alertaFetch("/api/restricciones/vigentes");
  if (!response.ok) throw new ApiError((await problem(response)).message, response.status);
  return ((await response.json()) as { data: RestriccionesVigentes }).data;
}
