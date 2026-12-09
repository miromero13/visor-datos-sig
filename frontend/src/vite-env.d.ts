/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string;
  /** Base URL of the self-hosted map server (styles, PMTiles, Photon, OSRM). Default: https://maps.devhooh.com */
  readonly VITE_MAP_SERVER_URL?: string;
  /** Google OAuth web client ID for Alerta Cruceña sign-in (Google Identity Services). Unset: no Google sign-in. */
  readonly VITE_GOOGLE_CLIENT_ID?: string;
  /** Hosts that keep the VisorDatosSIG landing at `/` (T12c): comma-separated exact hosts or `prefix.*`. Default: sig.devhooh.com,sig.* */
  readonly VITE_SIG_LANDING_HOSTS?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
