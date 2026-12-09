#!/usr/bin/env node
// Paquete WebAssembly de alerta-core para la Mesa de escenarios (PT-64).
//
// Genera `engine/alerta-wasm/pkg/` (`wasm-pack build --release --target web`), que Vite
// importa como `alerta-wasm` (alias en vite.config.ts). La salida está en .gitignore:
// nunca se versiona.
//
//   node scripts/wasm.mjs build            # npm run wasm: siempre compila
//   node scripts/wasm.mjs ensure           # npm run dev: compila si falta o está viejo; sin wasm-pack solo avisa
//   node scripts/wasm.mjs ensure --strict  # npm run build: sin paquete y sin wasm-pack, falla
//
// Busca wasm-pack y cargo también en /opt/homebrew/opt/rustup/bin y ~/.cargo/bin.
// En la imagen Docker el paquete llega ya compilado (etapa `wasm` del Dockerfile) y no
// hay fuentes de Rust: `ensure` lo acepta tal cual.
import { spawnSync } from "node:child_process";
import { existsSync, readdirSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { delimiter, dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
export const ENGINE_DIR = resolve(here, "..", "..", "engine");
export const CRATE_DIR = join(ENGINE_DIR, "alerta-wasm");
export const PKG_DIR = join(CRATE_DIR, "pkg");
const WASM = join(PKG_DIR, "alerta_wasm_bg.wasm");
const FUENTES = [
  join(CRATE_DIR, "src"),
  join(CRATE_DIR, "Cargo.toml"),
  join(ENGINE_DIR, "alerta-core", "src"),
  join(ENGINE_DIR, "alerta-core", "Cargo.toml"),
  join(ENGINE_DIR, "Cargo.toml"),
  join(ENGINE_DIR, "Cargo.lock"),
];

const env = () => ({
  ...process.env,
  PATH: ["/opt/homebrew/opt/rustup/bin", join(homedir(), ".cargo", "bin"), process.env.PATH ?? ""].join(delimiter),
});

function ultimaModificacion(path) {
  if (!existsSync(path)) return 0;
  const st = statSync(path);
  if (!st.isDirectory()) return st.mtimeMs;
  return readdirSync(path).reduce((max, nombre) => Math.max(max, ultimaModificacion(join(path, nombre))), 0);
}

/** `{ existe, desactualizado, conFuentes }` del paquete web. */
export function estadoWasm() {
  const existe = existsSync(join(PKG_DIR, "alerta_wasm.js")) && existsSync(WASM);
  const conFuentes = existsSync(join(CRATE_DIR, "src", "lib.rs"));
  const desactualizado = existe && conFuentes && Math.max(...FUENTES.map(ultimaModificacion)) > statSync(WASM).mtimeMs;
  return { existe, desactualizado, conFuentes };
}

export function wasmPackDisponible() {
  return spawnSync("wasm-pack", ["--version"], { env: env(), stdio: "ignore" }).status === 0;
}

/** Compila el paquete web; `true` si terminó bien. */
export function construirWasm({ silencioso = false } = {}) {
  const r = spawnSync("wasm-pack", ["build", "--release", "--target", "web", "--out-dir", "pkg", "--", "--locked"], {
    cwd: CRATE_DIR,
    env: env(),
    stdio: silencioso ? "pipe" : "inherit",
    encoding: "utf8",
  });
  if (r.status !== 0 && silencioso) process.stderr.write(`${r.stdout ?? ""}${r.stderr ?? ""}`);
  return r.status === 0;
}

/** `{ ok, motivo }`: el paquete queda disponible (y al día si hay fuentes y wasm-pack). */
export function asegurarWasm({ estricto = false, silencioso = false } = {}) {
  const estado = estadoWasm();
  if (estado.existe && !estado.desactualizado) return { ok: true, motivo: "paquete al día" };
  if (!estado.conFuentes) {
    return estado.existe ? { ok: true, motivo: "paquete sin fuentes para comparar" } : { ok: false, motivo: `falta ${PKG_DIR} y no están las fuentes de engine/alerta-wasm` };
  }
  if (!wasmPackDisponible()) {
    if (estado.existe) return { ok: true, motivo: "paquete desactualizado y wasm-pack no está instalado: se usa el que hay" };
    return { ok: false, motivo: "wasm-pack no está instalado (https://rustwasm.github.io/wasm-pack/) y falta engine/alerta-wasm/pkg" + (estricto ? "" : "; la Mesa de escenarios no va a cargar") };
  }
  return construirWasm({ silencioso }) ? { ok: true, motivo: "paquete compilado" } : { ok: false, motivo: "wasm-pack build falló" };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const [orden, opcion] = process.argv.slice(2);
  if (orden === "build") {
    process.exit(construirWasm() ? 0 : 1);
  } else if (orden === "ensure") {
    const estricto = opcion === "--strict";
    const r = asegurarWasm({ estricto });
    if (!r.ok) {
      console.error(`alerta-wasm: ${r.motivo}`);
      process.exit(estricto ? 1 : 0);
    }
    if (r.motivo !== "paquete al día") console.warn(`alerta-wasm: ${r.motivo}`);
  } else {
    console.error("Uso: node scripts/wasm.mjs build | ensure [--strict]");
    process.exit(2);
  }
}
