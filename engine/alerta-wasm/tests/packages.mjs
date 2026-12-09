// Paquetes de alerta-wasm disponibles para las pruebas en Node.
//
// - `pkg-node/` (`wasm-pack build --target nodejs --out-dir pkg-node`): CommonJS, el
//   módulo se instancia al cargarlo.
// - `pkg/` (`wasm-pack build --target web`, el que usa el panel): ES module; en Node se
//   instancia con `initSync` y los bytes del `.wasm`.
//
// `ALERTA_WASM_PKG=<directorio>` prueba solo ese paquete. Sin variable se prueban todos
// los que existan; si no hay ninguno, la carga falla con el comando para generarlos.
import { existsSync, readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";

const require = createRequire(import.meta.url);
const here = dirname(fileURLToPath(import.meta.url));

async function load(dir) {
  const js = join(dir, "alerta_wasm.js");
  if (!readFileSync(js, "utf8").includes("initSync")) return require(js);
  const mod = await import(pathToFileURL(js).href);
  mod.initSync({ module: readFileSync(join(dir, "alerta_wasm_bg.wasm")) });
  return mod;
}

/** `[{ name, mod }]` de cada paquete disponible. */
export async function loadPackages() {
  const dirs = process.env.ALERTA_WASM_PKG
    ? [resolve(process.env.ALERTA_WASM_PKG)]
    : ["pkg-node", "pkg"].map((d) => join(here, "..", d)).filter((d) => existsSync(join(d, "alerta_wasm.js")));
  if (dirs.length === 0) {
    throw new Error(
      "No hay paquete de alerta-wasm: corré `wasm-pack build --release --target web` (pkg/) " +
        "o `wasm-pack build --release --target nodejs --out-dir pkg-node` en engine/alerta-wasm.",
    );
  }
  const out = [];
  for (const dir of dirs) out.push({ name: dir.split(/[\\/]/).pop(), mod: await load(dir) });
  return out;
}
