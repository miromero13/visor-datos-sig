/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string;
  /** Base URL of the self-hosted map server (styles, PMTiles, Photon, OSRM). Default: https://maps.devhooh.com */
  readonly VITE_MAP_SERVER_URL?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
