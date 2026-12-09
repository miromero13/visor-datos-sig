import type { AlertaCoreModule } from "./motorEscenarios";

let cargando: Promise<AlertaCoreModule> | null = null;

/**
 * Loads alerta-core in WebAssembly (`alerta-wasm`, wasm-pack `--target web`) once. The dynamic import keeps the package
 * and its `.wasm` out of the public bundle: only the Mesa de escenarios chunk reaches it.
 */
export function cargarAlertaCore(): Promise<AlertaCoreModule> {
  cargando ??= import("alerta-wasm")
    .then(async (mod) => {
      await mod.default();
      return mod;
    })
    .catch((error: unknown) => {
      cargando = null;
      throw error;
    });
  return cargando;
}
