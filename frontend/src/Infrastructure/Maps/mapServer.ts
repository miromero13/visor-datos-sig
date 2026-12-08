import type { StyleSpecification } from "maplibre-gl";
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

let protocolReady: Promise<void> | null = null;

/** Loads MapLibre once, with its bundled worker and the pmtiles:// protocol the map-server styles use. */
export async function loadMapLibre() {
  const maplibre = await import("maplibre-gl");
  if (!protocolReady) {
    protocolReady = import("pmtiles").then(({ Protocol }) => {
      // Vite prebundles the main module; explicitly bundle its ESM worker too.
      maplibre.setWorkerUrl(workerUrl);
      maplibre.addProtocol("pmtiles", new Protocol({ metadata: true }).tile);
    }).catch((error) => {
      protocolReady = null;
      throw error;
    });
  }
  await protocolReady;
  return maplibre;
}
