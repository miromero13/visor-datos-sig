import type { StyleSpecification } from "maplibre-gl";
import type { Protocol } from "pmtiles";
import workerUrl from "maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url";

/** Self-hosted map server (PMTiles base map, styles, OSRM and Photon). Consumed as-is. */
export const DEFAULT_MAP_SERVER_URL = "https://maps.devhooh.com";
/** Styles published by the map server: bright for operation, dark for the fair mode. */
export type MapTheme = "bright" | "dark";
export type BasemapId = "none" | MapTheme;

export const MAP_ATTRIBUTION = [
  '© <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener noreferrer">OpenStreetMap</a> contributors',
  '© <a href="https://openmaptiles.org/" target="_blank" rel="noopener noreferrer">OpenMapTiles</a>',
];
export const MAP_ATTRIBUTION_TEXT = "© OpenStreetMap contributors · © OpenMapTiles";

export function mapServerUrl(): string {
  const configured = String(import.meta.env.VITE_MAP_SERVER_URL ?? "").trim().replace(/\/+$/, "");
  return configured || DEFAULT_MAP_SERVER_URL;
}

/**
 * Extent of the map server's `bolivia.pmtiles` (PMTiles v3 header, read 2026-12-09): the Alerta maps cannot pan
 * outside it, so nobody ends up looking at tiles that do not exist. [[west, south], [east, north]].
 */
export const LIMITES_BOLIVIA: [[number, number], [number, number]] = [[-69.656754, -22.925511], [-57.434807, -9.63866]];
/** Farthest zoom-out of the Alerta maps: the whole country at most, never the world. */
export const ZOOM_MINIMO_BOLIVIA = 5;

export function mapStyleUrl(theme: MapTheme = "bright"): string {
  return `${mapServerUrl()}/styles/${theme}.json`;
}

const blankStyle: StyleSpecification = {
  version: 8,
  sources: {},
  layers: [{ id: "background", type: "background", paint: { "background-color": "#ffffff" } }],
};

/** Style for a basemap choice: a map-server style URL, or a plain background with no remote tiles. */
export function basemapStyle(id: BasemapId): string | StyleSpecification {
  return id === "none" ? blankStyle : mapStyleUrl(id);
}

/** The single pmtiles:// protocol registered in MapLibre; the warm-up adds its archives here so the map reuses them. */
let protocolReady: Promise<Protocol> | null = null;
/** One shared MapLibre import, so the warm-up and the map never start two concurrent loads. */
let maplibreReady: Promise<typeof import("maplibre-gl")> | null = null;

/** Loads MapLibre once, with its bundled worker and the pmtiles:// protocol the map-server styles use. */
export async function loadMapLibre() {
  if (!maplibreReady) {
    maplibreReady = import("maplibre-gl").catch((error) => {
      maplibreReady = null;
      throw error;
    });
  }
  const maplibre = await maplibreReady;
  if (!protocolReady) {
    protocolReady = import("pmtiles").then(({ Protocol }) => {
      // Vite prebundles the main module; explicitly bundle its ESM worker too.
      maplibre.setWorkerUrl(workerUrl);
      const protocol = new Protocol({ metadata: true });
      maplibre.addProtocol("pmtiles", protocol.tile);
      return protocol;
    }).catch((error) => {
      protocolReady = null;
      throw error;
    });
  }
  await protocolReady;
  return maplibre;
}

const PMTILES_PREFIX = "pmtiles://";
const precargas = new Map<MapTheme, Promise<void>>();
const archivosPrecargados = new Set<string>();

function preconectar(origin: string) {
  if (typeof document === "undefined") return;
  const existe = Array.from(document.head.querySelectorAll<HTMLLinkElement>('link[rel="preconnect"]'))
    .some((link) => link.getAttribute("href") === origin);
  if (existe) return;
  const link = document.createElement("link");
  link.rel = "preconnect";
  link.href = origin;
  link.setAttribute("crossorigin", "");
  document.head.appendChild(link);
}

async function precargar(theme: MapTheme) {
  preconectar(mapServerUrl());
  // MapLibre, the pmtiles protocol and the style download in parallel instead of one after the other.
  const protocol = loadMapLibre().then(() => protocolReady!);
  protocol.catch(() => { /* the map retries on its own */ });
  const [respuesta, { PMTiles }] = await Promise.all([fetch(mapStyleUrl(theme)), import("pmtiles")]);
  if (!respuesta.ok) return;
  const style = (await respuesta.json()) as Partial<StyleSpecification>;
  const urls = Object.values(style.sources ?? {})
    .map((source) => (source as { url?: unknown }).url)
    .filter((url): url is string => typeof url === "string" && url.startsWith(PMTILES_PREFIX))
    .map((url) => url.slice(PMTILES_PREFIX.length));
  await Promise.all(urls.filter((url) => !archivosPrecargados.has(url)).map(async (url) => {
    archivosPrecargados.add(url);
    const archivo = new PMTiles(url);
    // Header + root directory start now and land in the archive's cache before the map asks for them.
    const cabecera = archivo.getHeader();
    cabecera.catch(() => { /* the map requests it again */ });
    const registrado = await protocol;
    if (!registrado.get(url)) registrado.add(archivo);
    await cabecera;
  }));
}

/**
 * Warms up the map before it mounts (T41d): preconnects to the map server, loads MapLibre with its pmtiles:// protocol
 * and, from the style, registers each PMTiles archive on that same protocol with its header already requested. Once per
 * theme; every failure is swallowed so the map then loads normally.
 */
export function precargarMapa(theme: MapTheme = "bright"): Promise<void> {
  let precarga = precargas.get(theme);
  if (!precarga) {
    precarga = precargar(theme).catch(() => undefined);
    precargas.set(theme, precarga);
  }
  return precarga;
}
