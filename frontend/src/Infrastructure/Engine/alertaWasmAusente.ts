/**
 * Stand-in for `alerta-wasm` when engine/alerta-wasm/pkg was not built (`vite.config.ts` aliases it only for dev and
 * tests; `npm run build` refuses to build without the real package). Loading it fails with the command that builds
 * the package, so the Mesa de escenarios shows its engine error instead of a bundler error.
 */
export const MOTIVO_WASM_AUSENTE = "El paquete alerta-wasm no está compilado: corré `npm run wasm` en frontend/ (necesita Rust y wasm-pack).";

export default async function init(): Promise<never> {
  throw new Error(MOTIVO_WASM_AUSENTE);
}
