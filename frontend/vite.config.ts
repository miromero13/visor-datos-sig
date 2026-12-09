import { existsSync } from 'node:fs'
import { defineConfig } from 'vitest/config'
import { loadEnv, searchForWorkspaceRoot } from 'vite'
import react from '@vitejs/plugin-react'
import tailwindcss from '@tailwindcss/vite'

// alerta-core in WebAssembly for the Mesa de escenarios (PT-64): `npm run wasm` (scripts/wasm.mjs) builds it into
// engine/alerta-wasm/pkg (gitignored); only the lazily loaded /panel/escenarios chunk imports it.
const alertaWasmDir = new URL('../engine/alerta-wasm/pkg/', import.meta.url).pathname
const alertaWasmEntry = `${alertaWasmDir}alerta_wasm.js`
// Without the package, dev and tests use a stand-in that fails at load with the build command (the Mesa shows its
// engine error); a production build never falls back to it.
const alertaWasmAusente = new URL('./src/Infrastructure/Engine/alertaWasmAusente.ts', import.meta.url).pathname

export default defineConfig(({ mode, command }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const wasmCompilado = existsSync(alertaWasmEntry)
  if (!wasmCompilado && command === 'build') {
    throw new Error(`Falta ${alertaWasmEntry}: corré \`npm run wasm\` (Rust + wasm-pack) antes de compilar.`)
  }
  const apiTarget = env.VITE_API_BASE_URL || 'http://localhost:5000'
  return {
    plugins: [react(), tailwindcss()],
    server: {
      // /hubs lleva el WebSocket de SignalR (/hubs/operacion): sin ws el tiempo real no anda en desarrollo.
      proxy: { '/api': apiTarget, '/hubs': { target: apiTarget, ws: true } },
      fs: { allow: [searchForWorkspaceRoot(process.cwd()), alertaWasmDir] },
    },
    resolve: {
      alias: {
        '@': new URL('./src', import.meta.url).pathname,
        'alerta-wasm': wasmCompilado ? alertaWasmEntry : alertaWasmAusente,
      },
    },
    test: {
      environment: 'jsdom',
      setupFiles: './src/test/setup.ts',
    },
  }
})
