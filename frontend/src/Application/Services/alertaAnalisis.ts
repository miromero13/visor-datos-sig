import { apiUrl } from "./auth";
import { alertaFetch, problem } from "./alertaAuth";
import { ApiError } from "./alertaEquipo";
import type { Bbox } from "./alertaPublic";
import type { TipoServicio } from "./serviciosEmergencia";
import type { CeldaAccesibilidad } from "@/Infrastructure/Engine/motorEscenarios";

/**
 * Spatial analysis API client (plan Etapa 9, §8; T25/T27). Shapes match `AnalisisEndpoints.cs` 1:1.
 * Public endpoints (`/api/public/*`) send no credentials; team endpoints (`/api/analisis/*`) require
 * `Validador` or `Administrador` via `alertaFetch` (cookie/session).
 */

export type EstadoOperativoServicio = "Operativo" | "Parcial" | "FueraDeServicio" | "PorVerificar";

export interface TipoServicioCatalogoApi {
  codigo: string;
  nombre: string;
  descripcion: string | null;
  icono: string;
  colorHex: string;
  enAccesibilidad: boolean;
  tagOsmQuery: string | null;
  orden: number;
  activo: boolean;
  esSistema: boolean;
  cantidad?: number | null;
}

export interface ServicioPublicoApi {
  id: string;
  idNumero?: number;
  tipo: TipoServicio;
  nombre: string | null;
  lat: number;
  lon: number;
  direccion?: string | null;
  referenciaZona?: string | null;
  telefono?: string | null;
  horario?: string | null;
  estadoOperativo?: EstadoOperativoServicio;
  origen?: "OsmPbf" | "Overpass" | "Manual" | string;
  verificadoManual?: boolean;
  notas?: string | null;
  metadatos?: Record<string, unknown> | null;
  activo?: boolean;
  fuente: string | null;
  fecha: string | null;
  actualizadoEn?: string | null;
  osm: string | null;
}

export interface FiltroServiciosPublicos {
  tipos?: string[];
  bbox?: Bbox;
  q?: string;
  soloOperativos?: boolean;
}

export interface PresetCoberturaApi {
  codigo: string;
  nombre: string;
  descripcion: string;
  sur: number;
  oeste: number;
  norte: number;
  este: number;
}

export interface PropiedadesHexCobertura {
  idHex: string;
  enRedVial: boolean;
  origen: string;
  poblacion: number | null;
}

export interface RespuestaCoberturaHexagonos {
  resumen: {
    totalHexagonos: number;
    enBaseDatos: number;
    conRedVial: number;
    soloCobertura: number;
    expansionPanel: number;
    truncado: boolean;
  };
  presets: PresetCoberturaApi[];
  hexagonos: GeoJSON.FeatureCollection<GeoJSON.Polygon, PropiedadesHexCobertura> | null;
}

export interface SolicitudExpandirHexagonos {
  modo: "preset" | "bbox" | "anillos" | "celdas";
  preset?: string;
  bbox?: { sur: number; oeste: number; norte: number; este: number };
  lat?: number;
  lon?: number;
  anillosK?: number;
  celdas?: string[];
  fuente?: string;
}

export interface RespuestaExpandirHexagonos {
  solicitados: number;
  agregados: number;
  yaExistentes: number;
  conRedVial: number;
  sinRedVial: number;
  requiereRecompilarGrafo: boolean;
  nota: string;
}

export interface ItemPrevisualizacionSyncApi {
  accion: "Nuevo" | "Actualizable" | "ProtegidoManual" | "SinCambios";
  motivo: string | null;
  osmTipo: "N" | "W" | "R";
  osmId: number;
  tipo: string;
  nombre: string | null;
  lat: number;
  lon: number;
  direccion: string | null;
  referenciaZona: string | null;
  telefono: string | null;
  horario: string | null;
  metadatosJson: string | null;
  idExistente: number | null;
}

export interface RespuestaPrevisualizacionSyncApi {
  resumen: {
    totalConsultados: number;
    nuevos: number;
    actualizables: number;
    protegidosManuales: number;
    sinCambios: number;
  };
  fuente: string;
  consultadoEn: string;
  items: ItemPrevisualizacionSyncApi[];
}

export interface RespuestaAplicarSyncApi {
  insertados: number;
  actualizados: number;
  omitidosProtegidos: number;
}

export interface DireccionGeocodificadaApi {
  direccion: string | null;
  referenciaZona: string | null;
  displayName: string | null;
  enCache: boolean;
}

export interface SolicitudServicioAdmin {
  tipo: string;
  nombre: string;
  lat: number;
  lon: number;
  direccion?: string | null;
  referenciaZona?: string | null;
  telefono?: string | null;
  horario?: string | null;
  estadoOperativo?: EstadoOperativoServicio;
  notas?: string | null;
  metadatos?: Record<string, unknown> | null;
  verificadoManual?: boolean;
  fuente?: string | null;
}

export interface SolicitudTipoServicioAdmin {
  codigo?: string;
  nombre: string;
  descripcion?: string | null;
  icono?: string;
  colorHex: string;
  enAccesibilidad: boolean;
  tagOsmQuery?: string | null;
  orden?: number;
  activo?: boolean;
}

export interface RespuestaServiciosPublicos {
  items: ServicioPublicoApi[];
  fuente: string | null;
  fecha: string | null;
  nota: string | null;
}

export interface PropiedadesHexAccesibilidad {
  idHex: string;
  costoMs: number | null;
  minutos: number | null;
  costoMsBase: number | null;
  minutosBase: number | null;
  diferenciaMinutos: number | null;
  poblacion: number | null;
}

export type HexagonosAccesibilidad = GeoJSON.FeatureCollection<GeoJSON.Polygon, PropiedadesHexAccesibilidad>;

export interface ResumenAccesibilidad {
  celdas?: number;
  celdasSinRuta?: number;
  serviciosEnRed: number;
  serviciosFueraDeRed: number;
  idsServiciosFueraDeRed: number[];
}

export interface UmbralAccesibilidad {
  minutos: number | null;
  justificacion: string | null;
  poblacionSobreUmbral: number | null;
  poblacionSinRuta: number | null;
  poblacionSinDato: number | null;
  nota: string;
}

export interface FuentesAccesibilidad {
  servicios: { fuente: string | null; fecha: string | null };
  red: { fuente: string; fecha: string | null; idArchivoGrafo: number; sha256: string };
  poblacion: { fuente: string; fecha: string } | null;
  restricciones: { fuente: string; cantidad: number; instante: string | null };
}

export interface CalculoAccesibilidad {
  ms: number;
  enCache: boolean;
  calculadoEn: string;
}

export interface RespuestaAccesibilidad {
  escenario: string;
  idEscenario: number | null;
  nombre?: string | null;
  servicio: TipoServicio;
  instante: string;
  hexagonos: HexagonosAccesibilidad;
  resumen: ResumenAccesibilidad | null;
  comparacionBase?: string;
  umbral: UmbralAccesibilidad;
  fuentes: FuentesAccesibilidad;
  calculo: CalculoAccesibilidad;
}

export interface EscenarioResumen {
  id: number;
  tipo: string;
  nombre: string | null;
  fecha: string;
  instante: string;
  cantidadTramos: number;
  grafo: { idArchivoGrafo: number; idInstantanea: number; sha256: string };
  calculoMs: number;
}

export interface TramoEscenarioApi {
  idTramo: number;
  tipo: "Bloqueo" | "Penalizacion";
  factor: number | null;
  desde: string | null;
  hasta: string | null;
}

export interface SolicitudGuardarEscenario {
  nombre: string | null;
  instante: string;
  tramos: TramoEscenarioApi[];
}

export interface EscenarioGuardado {
  id: number;
  tipo: string;
  nombre: string | null;
  fecha: string;
  instante: string;
  grafo: { idArchivoGrafo: number; idInstantanea: number; sha256: string };
  sumaServicios: string;
  maxAjusteM: number;
  tramos: TramoEscenarioApi[];
  calculoMs: number;
}

export interface RespuestaGuardarEscenario {
  escenario: EscenarioGuardado;
  resultados: Record<TipoServicio, { hexagonos: HexagonosAccesibilidad; resumen: ResumenAccesibilidad }>;
  calculo: CalculoAccesibilidad;
}

export interface PropiedadesZonaGi {
  idHex: string;
  reportes: number;
  vecinos: number;
  z: number;
  p: number;
  concentracion: "Alta" | "Baja";
}

export interface RespuestaConcentracion {
  desde: string;
  hasta: string;
  categoria: string | null;
  idTipo: number | null;
  anillos: number;
  alfa: number;
  celdasAnalizadas: number;
  reportes: number;
  reportesFueraDelArea: number;
  zonas: GeoJSON.FeatureCollection<GeoJSON.Polygon, PropiedadesZonaGi>;
  metodo: string;
  aviso: string;
  nota: string | null;
}

export interface PropiedadesTramoSusceptibilidad {
  idTramo: number;
  indice: number;
  clase: string;
  versionModelo: string;
}

export interface RespuestaSusceptibilidad {
  idInstantanea: number;
  versionModelo: string | null;
  fuente: string | null;
  fechaModelo: string | null;
  clases: string[];
  tramos: GeoJSON.FeatureCollection<GeoJSON.LineString, PropiedadesTramoSusceptibilidad>;
  nota: string;
}

const round = (value: number) => Number(value.toFixed(6));

async function leerPublico<T>(path: string, fallback: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(apiUrl(path), { signal });
  if (!response.ok) throw new ApiError((await problem(response, fallback)).message, response.status);
  return ((await response.json()) as { data: T }).data;
}

async function leerEquipo<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await alertaFetch(path, init);
  if (!response.ok) throw new ApiError((await problem(response)).message, response.status);
  return ((await response.json()) as { data: T }).data;
}

/** Public catalog of active service categories with item counts. */
export async function getTiposServicioPublicos(signal?: AbortSignal): Promise<TipoServicioCatalogoApi[]> {
  const data = await leerPublico<{ items: TipoServicioCatalogoApi[] }>(
    "/api/public/tipos-servicio",
    "No pudimos consultar el catálogo de servicios.",
    signal,
  );
  return data.items ?? [];
}

/** Public list of services (all active categories or filtered by `tipos`, `bbox`, `q`, `soloOperativos`). */
export function getServiciosPublicos(
  filtroOrSignal?: FiltroServiciosPublicos | AbortSignal,
  signal?: AbortSignal,
): Promise<RespuestaServiciosPublicos> {
  const esSignal = typeof AbortSignal !== "undefined" && filtroOrSignal instanceof AbortSignal;
  const filtro = esSignal ? undefined : (filtroOrSignal as FiltroServiciosPublicos | undefined);
  const sig = esSignal ? filtroOrSignal : signal;
  const params = new URLSearchParams();
  if (filtro?.tipos?.length) params.set("tipos", filtro.tipos.join(","));
  if (filtro?.bbox) params.set("bbox", filtro.bbox.map(round).join(","));
  if (filtro?.q?.trim()) params.set("q", filtro.q.trim());
  if (filtro?.soloOperativos) params.set("soloOperativos", "true");
  const qs = params.toString();
  return leerPublico<RespuestaServiciosPublicos>(
    qs ? `/api/public/servicios?${qs}` : "/api/public/servicios",
    "No pudimos consultar los servicios de emergencia.",
    sig,
  );
}

/** H3 coverage summary and polygons filtered by optional `bbox` (`Validador` | `Administrador`). */
export function getCoberturaHexagonos(bbox?: Bbox, incluirGeometria = true): Promise<RespuestaCoberturaHexagonos> {
  const params = new URLSearchParams({ incluirGeometria: String(incluirGeometria) });
  if (bbox) params.set("bbox", bbox.map(round).join(","));
  return leerEquipo<RespuestaCoberturaHexagonos>(`/api/analisis/hexagonos/cobertura?${params}`);
}

/** Expands H3 resolution-9 hexagons by preset, bbox, rings or cell list (`Administrador`). */
export function expandirHexagonos(solicitud: SolicitudExpandirHexagonos): Promise<RespuestaExpandirHexagonos> {
  return leerEquipo<RespuestaExpandirHexagonos>("/api/admin/hexagonos/expandir", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

/** Removes manually expanded H3 hexagons (never deletes WorldPop base cells, `Administrador`). */
export function quitarExpansionHexagonos(solicitud: {
  celdas?: string[];
  bbox?: { sur: number; oeste: number; norte: number; este: number };
}): Promise<{ eliminados: number; nota: string }> {
  return leerEquipo<{ eliminados: number; nota: string }>("/api/admin/hexagonos/quitar-expansion", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

/** Admin catalog of all service categories (active and inactive, `Administrador`). */
export async function getTiposServicioAdmin(): Promise<TipoServicioCatalogoApi[]> {
  return (await leerEquipo<{ items: TipoServicioCatalogoApi[] }>("/api/admin/tipos-servicio")).items ?? [];
}

export function crearTipoServicioAdmin(solicitud: SolicitudTipoServicioAdmin): Promise<TipoServicioCatalogoApi> {
  return leerEquipo<TipoServicioCatalogoApi>("/api/admin/tipos-servicio", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

export function actualizarTipoServicioAdmin(codigo: string, solicitud: SolicitudTipoServicioAdmin): Promise<TipoServicioCatalogoApi> {
  return leerEquipo<TipoServicioCatalogoApi>(`/api/admin/tipos-servicio/${encodeURIComponent(codigo)}`, {
    method: "PUT",
    body: JSON.stringify(solicitud),
  });
}

/** Operational list of services with filters (`Validador` | `Administrador`). */
export function getServiciosAdmin(filtro?: {
  tipo?: string;
  estado?: string;
  origen?: string;
  q?: string;
  incluirInactivos?: boolean;
}): Promise<{ items: ServicioPublicoApi[]; resumen: { total: number; activos: number; verificadosManuales: number; conDireccion: number } }> {
  const params = new URLSearchParams();
  if (filtro?.tipo) params.set("tipo", filtro.tipo);
  if (filtro?.estado) params.set("estado", filtro.estado);
  if (filtro?.origen) params.set("origen", filtro.origen);
  if (filtro?.q?.trim()) params.set("q", filtro.q.trim());
  if (filtro?.incluirInactivos !== undefined) params.set("incluirInactivos", String(filtro.incluirInactivos));
  const qs = params.toString();
  return leerEquipo(qs ? `/api/admin/servicios?${qs}` : "/api/admin/servicios");
}

export function crearServicioAdmin(solicitud: SolicitudServicioAdmin): Promise<ServicioPublicoApi> {
  return leerEquipo<ServicioPublicoApi>("/api/admin/servicios", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

export function actualizarServicioAdmin(id: number, solicitud: SolicitudServicioAdmin): Promise<ServicioPublicoApi> {
  return leerEquipo<ServicioPublicoApi>(`/api/admin/servicios/${id}`, {
    method: "PUT",
    body: JSON.stringify(solicitud),
  });
}

export function cambiarActivoServicioAdmin(id: number, activo: boolean): Promise<ServicioPublicoApi> {
  return leerEquipo<ServicioPublicoApi>(`/api/admin/servicios/${id}/activo`, {
    method: "PATCH",
    body: JSON.stringify({ activo }),
  });
}

export function geocodificarInversaAdmin(lat: number, lon: number): Promise<DireccionGeocodificadaApi | null> {
  return leerEquipo<DireccionGeocodificadaApi | null>("/api/admin/servicios/geocodificar-inversa", {
    method: "POST",
    body: JSON.stringify({ lat, lon }),
  });
}

export function previsualizarSyncServiciosAdmin(solicitud: {
  tipos?: string[];
  preset?: string;
  bbox?: { sur: number; oeste: number; norte: number; este: number };
}): Promise<RespuestaPrevisualizacionSyncApi> {
  return leerEquipo<RespuestaPrevisualizacionSyncApi>("/api/admin/servicios/sincronizar/previsualizar", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

export function aplicarSyncServiciosAdmin(items: Array<{
  osmTipo: string;
  osmId: number;
  tipo: string;
  nombre: string | null;
  lat: number;
  lon: number;
  direccion: string | null;
  referenciaZona: string | null;
  telefono: string | null;
  horario: string | null;
  metadatosJson: string | null;
}>): Promise<RespuestaAplicarSyncApi> {
  return leerEquipo<RespuestaAplicarSyncApi>("/api/admin/servicios/sincronizar/aplicar", {
    method: "POST",
    body: JSON.stringify({ items }),
  });
}

/** Public accessibility (`Actual` vs `Base`) with source and date (D8). */
export function getAccesibilidadPublica(servicio: TipoServicio, bbox?: Bbox, signal?: AbortSignal): Promise<RespuestaAccesibilidad> {
  const params = new URLSearchParams({ servicio });
  if (bbox) params.set("bbox", bbox.map(round).join(","));
  return leerPublico<RespuestaAccesibilidad>(`/api/public/accesibilidad?${params}`, "No pudimos cargar la accesibilidad.", signal);
}

/** Team accessibility for `Base`, `Actual`, or a saved scenario id (`Validador` | `Administrador`). */
export function getAccesibilidadEquipo(escenario: "Base" | "Actual" | number, servicio: TipoServicio, bbox?: Bbox): Promise<RespuestaAccesibilidad> {
  const params = new URLSearchParams({ escenario: String(escenario), servicio });
  if (bbox) params.set("bbox", bbox.map(round).join(","));
  return leerEquipo<RespuestaAccesibilidad>(`/api/analisis/accesibilidad?${params}`);
}

/** Saved Mesa scenarios, newest first (`Validador` | `Administrador`). */
export async function listarEscenarios(): Promise<EscenarioResumen[]> {
  return (await leerEquipo<{ items: EscenarioResumen[] }>("/api/analisis/escenarios")).items ?? [];
}

/** Saves a confirmed Mesa scenario and persists its accessibility for Hospital and Bomberos (`Validador` | `Administrador`). */
export function guardarEscenario(solicitud: SolicitudGuardarEscenario): Promise<RespuestaGuardarEscenario> {
  return leerEquipo<RespuestaGuardarEscenario>("/api/analisis/escenarios", {
    method: "POST",
    body: JSON.stringify(solicitud),
  });
}

/** Gi* report concentration over H3 cells (`Validador` | `Administrador`). */
export function getConcentracion(filtro: { desde: string; hasta: string; categoria?: string | null; tipo?: number | null }): Promise<RespuestaConcentracion> {
  const params = new URLSearchParams({ desde: filtro.desde, hasta: filtro.hasta });
  if (filtro.categoria) params.set("categoria", filtro.categoria);
  if (filtro.tipo !== undefined && filtro.tipo !== null) params.set("tipo", String(filtro.tipo));
  return leerEquipo<RespuestaConcentracion>(`/api/analisis/concentracion?${params}`);
}

/** Flood susceptibility per road segment in `bbox` (`Validador` | `Administrador`). */
export function getSusceptibilidad(bbox: Bbox): Promise<RespuestaSusceptibilidad> {
  const params = new URLSearchParams({ bbox: bbox.map(round).join(",") });
  return leerEquipo<RespuestaSusceptibilidad>(`/api/analisis/susceptibilidad?${params}`);
}

/**
 * Population over threshold computed identically to `AnalisisEndpoints.Umbral` (no invented threshold: if `minutos` or
 * `justificacion` is missing, population counts stay null).
 */
export function evaluarUmbral(
  celdas: CeldaAccesibilidad[],
  poblacionPorHex: ReadonlyMap<string, number>,
  umbral: Pick<UmbralAccesibilidad, "minutos" | "justificacion">,
): UmbralAccesibilidad {
  if (umbral.minutos === null || !Number.isFinite(umbral.minutos)) {
    return {
      minutos: null,
      justificacion: null,
      poblacionSobreUmbral: null,
      poblacionSinRuta: null,
      poblacionSinDato: null,
      nota: "No hay un umbral configurado (Analisis__UmbralMinutos con su Analisis__UmbralJustificacion): el indicador de población queda vacío; no se usa un valor inventado.",
    };
  }
  const just = umbral.justificacion?.trim() ?? "";
  if (!just) {
    return {
      minutos: null,
      justificacion: null,
      poblacionSobreUmbral: null,
      poblacionSinRuta: null,
      poblacionSinDato: null,
      nota: "Analisis__UmbralMinutos está configurado sin Analisis__UmbralJustificacion: no se aplica un umbral sin justificar.",
    };
  }
  if (poblacionPorHex.size === 0) {
    return {
      minutos: umbral.minutos,
      justificacion: just,
      poblacionSobreUmbral: null,
      poblacionSinRuta: null,
      poblacionSinDato: null,
      nota: "Falta cargar la población por hexágono (dbo.Hexagonos): el indicador queda vacío.",
    };
  }
  const porHex = new Map(celdas.map((c) => [c.idHex, c]));
  let sobre = 0;
  let sinRuta = 0;
  let sinDato = 0;
  for (const [idHex, pob] of poblacionPorHex) {
    const c = porHex.get(idHex);
    if (!c) sinDato += pob;
    else if (c.minutos === null) sinRuta += pob;
    else if (c.minutos > umbral.minutos) sobre += pob;
  }
  return {
    minutos: umbral.minutos,
    justificacion: just,
    poblacionSobreUmbral: sobre,
    poblacionSinRuta: sinRuta,
    poblacionSinDato: sinDato,
    nota: `Población de los hexágonos a más de ${umbral.minutos} minutos del servicio más cercano, en toda el área. Aparte: sin ruta (ningún servicio alcanzable) y sin dato (hexágonos sin nodos de la red vial).`,
  };
}

/**
 * Merges live browser WASM cell accessibility onto the H3 polygons & population received from the Base API response,
 * producing the exact `HexagonosAccesibilidad` GeoJSON shape of `GET /api/analisis/accesibilidad`.
 */
export function construirHexagonosSimulados(
  celdas: CeldaAccesibilidad[],
  baseCeldas: CeldaAccesibilidad[] | null,
  baseHex: HexagonosAccesibilidad,
): HexagonosAccesibilidad {
  const geomPorHex = new Map(baseHex.features.map((f) => [f.properties.idHex, f]));
  const basePorHex = baseCeldas ? new Map(baseCeldas.map((c) => [c.idHex, c])) : null;
  const features: Array<GeoJSON.Feature<GeoJSON.Polygon, PropiedadesHexAccesibilidad>> = [];
  for (const celda of celdas) {
    const ref = geomPorHex.get(celda.idHex);
    if (!ref) continue;
    const b = basePorHex?.get(celda.idHex) ?? null;
    const diferenciaMinutos = basePorHex && celda.minutos !== null && b && b.minutos !== null ? celda.minutos - b.minutos : null;
    features.push({
      type: "Feature",
      id: celda.idHex,
      geometry: ref.geometry,
      properties: {
        idHex: celda.idHex,
        costoMs: celda.costoMs,
        minutos: celda.minutos,
        costoMsBase: basePorHex ? (b?.costoMs ?? null) : null,
        minutosBase: basePorHex ? (b?.minutos ?? null) : null,
        diferenciaMinutos,
        poblacion: ref.properties.poblacion ?? null,
      },
    });
  }
  return { type: "FeatureCollection", features };
}
