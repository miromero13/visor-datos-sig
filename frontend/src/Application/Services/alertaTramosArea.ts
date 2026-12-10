import { alertaFetch, problem } from "./alertaAuth";
import { ApiError } from "./alertaEquipo";

export const ZOOM_MINIMO_TRAMOS_AREA = 14;
const LADO_MAXIMO = 0.05;
const MAX_DIVISIONES = 5;
const MAX_CONSULTAS = 32;
const LIMITE_AREA = "El área supera el límite de consulta. Reducí el bbox y volvé a intentar.";

export type BboxTramosArea = readonly [minLon: number, minLat: number, maxLon: number, maxLat: number];
export interface VistaTramosArea { zoom: number; bbox: BboxTramosArea }
export interface VersionTramosArea { idInstantanea: number; idArchivoGrafo: number }
export interface MetadatosTramoArea {
  idTramo: number;
  nombre: string | null;
  clase: string | null;
  longitudM: number | null;
  nivelSusceptibilidad: "alta" | "media" | "baja" | null;
  indiceSusceptibilidad: number | null;
}
export type TramoArea = GeoJSON.Feature<GeoJSON.LineString, MetadatosTramoArea> & { id: number };
export interface TramosArea extends GeoJSON.FeatureCollection<GeoJSON.LineString, MetadatosTramoArea>, VersionTramosArea {
  features: TramoArea[];
}

export class ErrorTramosArea extends Error {
  constructor(readonly codigo: "respuesta-invalida" | "version-mixta") {
    super(codigo === "version-mixta"
      ? "Cambió el grafo vial durante la consulta. Volvé a consultar el área."
      : "La API no devolvió un área de tramos válida y completa.");
  }
}

export function mismaVersionTramosArea(a: VersionTramosArea, b: VersionTramosArea): boolean {
  return a.idInstantanea === b.idInstantanea && a.idArchivoGrafo === b.idArchivoGrafo;
}

export function zoomTramosAreaHabilitado(zoom: number): boolean {
  return Number.isFinite(zoom) && zoom >= ZOOM_MINIMO_TRAMOS_AREA;
}

const objeto = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);
const enteroSeguro = (v: unknown): v is number => typeof v === "number" && Number.isSafeInteger(v);
const entre = (v: unknown, min: number, max: number): v is number =>
  typeof v === "number" && Number.isFinite(v) && v >= min && v <= max;
const textoONulo = (v: unknown) => typeof v === "string" || v === null;

function validarBbox(bbox: BboxTramosArea): void {
  if (!Array.isArray(bbox) || bbox.length !== 4) throw new RangeError("Indicá cuatro coordenadas para el área.");
  const [o, s, e, n] = bbox;
  if (!entre(o, -180, 180) || !entre(e, -180, 180) || !entre(s, -90, 90) || !entre(n, -90, 90) || o >= e || s >= n) {
    throw new RangeError("Indicá un área válida en grados WGS 84, sin cruzar el antimeridiano.");
  }
}

function esTramo(v: unknown): v is TramoArea {
  if (!objeto(v) || v.type !== "Feature" || !enteroSeguro(v.id)) return false;
  const { geometry: g, properties: p } = v;
  return objeto(g) && g.type === "LineString" && Array.isArray(g.coordinates) && g.coordinates.length >= 2
    && g.coordinates.every((c: unknown) => Array.isArray(c) && c.length === 2 && entre(c[0], -180, 180) && entre(c[1], -90, 90))
    && objeto(p) && p.idTramo === v.id && textoONulo(p.nombre) && textoONulo(p.clase)
    && (p.longitudM === null || entre(p.longitudM, 0, Infinity))
    && (p.indiceSusceptibilidad === null || entre(p.indiceSusceptibilidad, 0, 1))
    && (p.nivelSusceptibilidad === null || p.nivelSusceptibilidad === "alta" || p.nivelSusceptibilidad === "media" || p.nivelSusceptibilidad === "baja");
}

async function leerArea(response: Response, signal?: AbortSignal): Promise<TramosArea> {
  let cuerpo: unknown;
  try {
    cuerpo = await response.json();
  } catch {
    signal?.throwIfAborted();
    throw new ErrorTramosArea("respuesta-invalida");
  }
  signal?.throwIfAborted();
  if (response.status !== 200 || !objeto(cuerpo) || !objeto(cuerpo.meta) || cuerpo.meta.completo !== true || !objeto(cuerpo.data)) {
    throw new ErrorTramosArea("respuesta-invalida");
  }
  const { type, idInstantanea, idArchivoGrafo, features } = cuerpo.data;
  if (type !== "FeatureCollection" || !enteroSeguro(idInstantanea) || idInstantanea < 1
    || !enteroSeguro(idArchivoGrafo) || idArchivoGrafo < 1 || !Array.isArray(features) || !features.every(esTramo)) {
    throw new ErrorTramosArea("respuesta-invalida");
  }
  return { type, idInstantanea, idArchivoGrafo, features };
}

function dividir(bbox: BboxTramosArea, profundidad: number, porLon: boolean): [BboxTramosArea, BboxTramosArea] {
  if (profundidad >= MAX_DIVISIONES) throw new ApiError(LIMITE_AREA, 422);
  const [o, s, e, n] = bbox;
  const medio = porLon ? (o + e) / 2 : (s + n) / 2;
  if (porLon && o < medio && medio < e) return [[o, s, medio, n], [medio, s, e, n]];
  if (!porLon && s < medio && medio < n) return [[o, s, e, medio], [o, medio, e, n]];
  throw new ApiError(LIMITE_AREA, 422); // no further representable midpoint
}

/** GET /api/tramos/area via the Alerta session. Below zoom 14 returns null without fetching.
 * Returns only complete data from one graph version, sorted by IdTramo. Throws on abort,
 * invalid bounds or payload, mixed versions, HTTP errors, or exhausted subdivision budget.
 */
export async function cargarTramosArea({ zoom, bbox }: VistaTramosArea, signal?: AbortSignal): Promise<TramosArea | null> {
  if (!zoomTramosAreaHabilitado(zoom)) return null;
  signal?.throwIfAborted();
  validarBbox(bbox);
  const tramos = new Map<number, TramoArea>();
  let version: VersionTramosArea | undefined;
  let consultas = 0;

  async function visitar(rect: BboxTramosArea, profundidad: number): Promise<void> {
    signal?.throwIfAborted();
    const [o, s, e, n] = rect;
    // Match the server's comparisons, including floating-point behavior at the boundary.
    const anchoExcedido = e > o + LADO_MAXIMO;
    const altoExcedido = n > s + LADO_MAXIMO;
    if (!anchoExcedido && !altoExcedido) {
      if (consultas >= MAX_CONSULTAS) throw new ApiError(LIMITE_AREA, 422);
      consultas++;
      const response = await alertaFetch(`/api/tramos/area?${new URLSearchParams({ bbox: rect.join(",") })}`, { signal, cache: "no-store" });
      signal?.throwIfAborted();
      // 422 has no partial data and does not distinguish density from either vertex budget.
      if (response.status !== 422) {
        if (!response.ok) {
          const error = await problem(response);
          signal?.throwIfAborted();
          throw new ApiError(error.message, response.status);
        }
        const area = await leerArea(response, signal);
        if (version && !mismaVersionTramosArea(version, area)) throw new ErrorTramosArea("version-mixta");
        const { idInstantanea, idArchivoGrafo } = area;
        version ??= { idInstantanea, idArchivoGrafo };
        for (const tramo of area.features) {
          if (!tramos.has(tramo.id)) tramos.set(tramo.id, tramo);
        }
        return;
      }
    }

    const porLon = anchoExcedido === altoExcedido ? e - o >= n - s : anchoExcedido;
    const [primera, segunda] = dividir(rect, profundidad, porLon);
    await visitar(primera, profundidad + 1);
    await visitar(segunda, profundidad + 1);
  }

  await visitar(bbox, 0);
  signal?.throwIfAborted();
  if (!version) throw new ErrorTramosArea("respuesta-invalida");
  return { type: "FeatureCollection", ...version, features: [...tramos.values()].sort((a, b) => a.id - b.id) };
}
