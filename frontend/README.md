# VisorDatosSIG frontend

Standalone Vite + React + TypeScript presentation app for the VisorDatosSIG academic project.

## Setup

Requirements: Node.js and npm.

```sh
cd frontend
npm install
npm run dev
```

The app provides `/` (project landing page), `/login` (backend-connected login), protected `/dashboard` (application home), `/profile` (account details and password change), and protected `/sources` (source analysis). Authenticated screens share the reusable `AuthenticatedLayout` shell for navigation, user identity, and logout. Lucide React supplies the interface icons. The profile password-change flow asks for the current password and the new password twice; the values stay in component memory only and are cleared after success. Build-time variables are listed in [Variables de entorno](#variables-de-entorno); leave `VITE_API_BASE_URL` empty to use the Vite proxy to `http://localhost:5000`. Create a production bundle with `npm run build`.

## UI foundation

Tailwind CSS v4 is connected through its Vite plugin. The generated shadcn/ui Button, Card, Input, and Alert components are owned in `src/components/ui` and used by the landing/login interface. `components.json`, the `@` source alias, CSS design tokens, and the `cn` utility package keep the setup ready for additional shadcn components. Their generated styling is customized to match the project palette and spacing. To regenerate the component set from the frontend directory, run `npx shadcn@latest add button card input alert`.

Inter is self-hosted from `@fontsource/inter`. React Router provides client-side routes. Vitest, jsdom, React Testing Library, jest-dom, and user-event support interface tests.

## Mapas de Alerta Cruceña en modo oscuro

Todos los mapas de Alerta Cruceña (mapa público, Mesa de escenarios, Sala de situación y mini mapa del admin de servicios) cargan el estilo y los teselados de `VITE_MAP_SERVER_URL` (maps.devhooh.com). En modo oscuro, `useBaseMap` ajusta el estilo `dark` en el navegador antes de dibujarlo, con `transformarEstiloAlerta` (`src/Infrastructure/Maps/salaEstiloOscuro.ts`): avenidas, anillos y nombres de barrio más visibles; el estilo claro queda tal como lo sirve el servidor. Es el comportamiento por defecto de todo mapa que le pasa `theme` a `useBaseMap` (un mapa puede dar su propio `transformStyle`); al cambiar de tema el estilo se recarga entero (`diff: false`) y vuelve a pasar por el ajuste. Los mapas del módulo de agua (monitoreo, asignación) no pasan `theme` y quedan sin cambios.

## Backend connection

Start the API from the repository root after sourcing `backend/.env`:

```sh
set -a
source backend/.env
set +a
dotnet run --project backend/VisorDatosSig.Api/VisorDatosSig.Api.csproj
```

The browser sends authentication and source-analysis requests to `/api/...`; leave `VITE_API_BASE_URL` empty (recommended) to use the existing Vite proxy to `http://localhost:5000`. If you set `VITE_API_BASE_URL=http://localhost:5000` instead, the API allows credentialed browser requests from the Vite origin `http://localhost:5173`. Access JWTs expire after 15 minutes; persistent refresh JWT cookies expire after 14 days when “remember me” is selected. Both tokens are held only in HttpOnly cookies, never in React state or browser storage. The protected `/api/auth/change-password` endpoint verifies the current password and stores a fresh PBKDF2-SHA256 hash and salt. Logout clears browser cookies; server-side token revocation is not implemented. Configure `Jwt__SigningKey` in the local `backend/.env` as documented in the backend README.

## Variables de entorno

Vite incrusta las `VITE_*` en el bundle al compilar (`npm run dev` / `npm run build`): no son secretas y nunca deben
llevar un secreto. Fuentes: `src/vite-env.d.ts`, `vite.config.ts`, `scripts/wasm.mjs` y los `ARG` de `Dockerfile`.

```bash
# --- Aplicación (Vite, en tiempo de compilación) ---
# URL base de la API. Opcional; sin valor por defecto: vacío, la web llama a /api/… del mismo origen y en desarrollo el
# proxy de Vite lo manda a http://localhost:5000 (también es el destino del proxy si se define). La imagen usa
# https://api-sig.devhooh.com. No es secreto.
export VITE_API_BASE_URL=http://localhost:5000
# URL del servidor de mapas propio (estilos, PMTiles, Photon, OSRM). Opcional; por defecto https://maps.devhooh.com.
# No es secreto.
export VITE_MAP_SERVER_URL=https://maps.devhooh.com
# ID de cliente OAuth web de Google para el inicio de sesión de Alerta Cruceña. Opcional; sin valor por defecto (sin él
# no se muestra el inicio con Google). No es secreto (identificador público); tiene que estar en GoogleAuth__ClientIds
# de la API.
export VITE_GOOGLE_CLIENT_ID=<id-cliente-web>
# Hosts que muestran la portada de VisorDatosSIG en /, separados por comas (host exacto o prefijo.*). Opcional; por
# defecto sig.devhooh.com,sig.*. No es secreto.
export VITE_SIG_LANDING_HOSTS=sig.devhooh.com,sig.*

# --- Compilación del motor en WebAssembly (npm run wasm) ---
# scripts/wasm.mjs agrega /opt/homebrew/opt/rustup/bin y ~/.cargo/bin al PATH para encontrar cargo y wasm-pack.
# Opcional; por defecto el PATH del sistema. No es secreto.
export PATH="$HOME/.cargo/bin:$PATH"

# --- Imagen Docker (solo producción, argumento de compilación) ---
# Versión de wasm-pack que instala la etapa wasm del Dockerfile. Opcional; por defecto 0.15.1. No es secreto.
export WASM_PACK_VERSION=0.15.1
```
