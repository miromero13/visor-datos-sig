// @vitest-environment node
//
// The Mesa de escenarios adapter over the REAL alerta-core WebAssembly package (`--target web`, the one the panel
// bundles), with the shared equivalence fixtures (engine/fixtures/equivalence, V38). It compiles the package first when
// it is missing or older than the Rust sources (scripts/wasm.mjs); without wasm-pack and without a package the suite
// is skipped with a message. CI must install wasm-pack in the web job so it never skips there.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { pathToFileURL } from "node:url";
import { afterAll, describe, expect, it } from "vitest";
import { asegurarWasm, ENGINE_DIR, PKG_DIR } from "../../../scripts/wasm.mjs";
import { MAX_AJUSTE_RUTA_CM, crearMotor } from "./motorEscenarios";

const preparado = asegurarWasm({ silencioso: true });
if (!preparado.ok) console.warn(`[motorEscenarios.wasm] SKIPPED: ${preparado.motivo}. Instalá wasm-pack o corré \`npm run wasm\`.`);

const fixtures = join(ENGINE_DIR, "fixtures", "equivalence");
const doc = (name) => JSON.parse(readFileSync(join(fixtures, `${name}.json`), "utf8"));
const punto = (c) => ({ lat: c.lat_e7 / 1e7, lon: c.lon_e7 / 1e7 });
const iso = (unix) => (unix >= 8_640_000_000_000 ? null : new Date(unix * 1000).toISOString());
const tramos = (restrictions) =>
  restrictions.map((r) => ({ idTramo: r.segment_id, tipo: r.kind, factor: r.factor_permille ?? null, origen: "vigente", desde: iso(r.desde), hasta: iso(r.hasta) }));

async function cargarPaquete() {
  const mod = await import(/* @vite-ignore */ pathToFileURL(join(PKG_DIR, "alerta_wasm.js")).href);
  mod.initSync({ module: readFileSync(join(PKG_DIR, "alerta_wasm_bg.wasm")) });
  return mod;
}

describe.skipIf(!preparado.ok)("motorEscenarios over the real alerta-wasm package", async () => {
  const mod = preparado.ok ? await cargarPaquete() : null;
  const motores = [];
  const motor = (name) => {
    const m = crearMotor(mod, readFileSync(join(fixtures, doc(name).graph)));
    motores.push(m);
    return m;
  };
  afterAll(() => motores.forEach((m) => m.liberar()));

  it.each([
    ["grilla", "puntos-bloqueo-astar"],
    ["grilla", "puntos-libre-astar"],
    ["geometria", "penalizado-por-geometria"],
  ])("%s / %s: the browser recompute equals the reference result (A*, scenario restrictions)", (name, id) => {
    const q = doc(name).queries.find((x) => x.id === id);
    expect(q.max_snap_cm).toBeLessThanOrEqual(MAX_AJUSTE_RUTA_CM);
    const r = motor(name).ruta(punto(q.from), punto(q.to), tramos(q.restrictions ?? []), new Date((q.t ?? 0) * 1000));
    expect(r.estado).toBe("ok");
    expect(r.tramos).toEqual(q.expected.segments);
    expect(r.duracionS).toBe(q.expected.cost_ms / 1000);
    expect(r.distanciaM).toBe(q.expected.length_cm / 100);
    expect(r.geometria.coordinates).toEqual(q.expected.geometry.map((c) => [c.lon_e7 / 1e7, c.lat_e7 / 1e7]));
    expect(r.ms).toBeGreaterThanOrEqual(0);
  });

  it("blocking a segment of the route by hand makes the route avoid it", () => {
    const q = doc("grilla").queries.find((x) => x.id === "puntos-libre-astar");
    const m = motor("grilla");
    const libre = m.ruta(punto(q.from), punto(q.to), [], new Date(0));
    expect(libre.estado).toBe("ok");
    const cortado = libre.tramos[Math.floor(libre.tramos.length / 2)];
    const r = m.ruta(punto(q.from), punto(q.to), [{ idTramo: cortado, tipo: "Bloqueo", factor: null, origen: "manual", desde: null, hasta: null }], new Date(0));
    expect(r.estado).toBe("ok");
    expect(r.tramos).not.toContain(cortado);
    expect(r.duracionS).toBeGreaterThanOrEqual(libre.duracionS);
  });

  it("a block on the only access gives SinRuta", () => {
    const q = doc("geometria").queries.find((x) => x.id === "acceso-bloqueado");
    const r = motor("geometria").ruta(punto(q.from), punto(q.to), tramos(q.restrictions), new Date(q.t * 1000));
    expect(r).toMatchObject({ estado: "SinRuta", desconocidos: [] });
  });

  it("snaps a tap and draws the segment it hits", () => {
    const q = doc("grilla").queries.find((x) => x.id === "puntos-libre-astar");
    const m = motor("grilla");
    const ajuste = m.ajustar(punto(q.from));
    expect(ajuste).not.toBeNull();
    const geometria = m.geometriaTramo(ajuste.idTramo);
    expect(geometria.type).toBe("MultiLineString");
    expect(geometria.coordinates[0].length).toBeGreaterThanOrEqual(2);
    expect(m.geometriaTramo(987654321)).toBeNull();
  });

  it("reports the graph metadata", () => {
    expect(motor("grilla").info).toMatchObject({ versionMotor: "test" });
  });

  it("V40: browser WASM accessibility equals the shared API/engine fixture for accesibilidad-simulado", () => {
    const q = doc("grilla").queries.find((x) => x.id === "accesibilidad-simulado");
    expect(q.max_snap_cm).toBe(MAX_AJUSTE_RUTA_CM);
    const servicios = q.origin_points.map(punto);
    const r = motor("grilla").accesibilidad(servicios, tramos(q.restrictions), new Date(q.t * 1000));
    expect(r.serviciosEnRed).toBe(servicios.length);
    expect(r.serviciosFueraDeRed).toBe(0);
    expect(r.ms).toBeGreaterThanOrEqual(0);
    expect(r.detalle).toEqual(
      q.expected.map((c) => ({
        idHex: c.cell,
        costoMs: c.min_cost_ms,
        minutos: c.min_cost_ms === null ? null : Math.floor((c.min_cost_ms + 59_999) / 60_000),
      })),
    );
  });

  it("V40: skips out-of-network service points like AccesibilidadService without throwing", () => {
    const q = doc("grilla").queries.find((x) => x.id === "accesibilidad-simulado");
    const servicios = [...q.origin_points.map(punto), { lat: -16.0, lon: -63.0 }];
    const r = motor("grilla").accesibilidad(servicios, tramos(q.restrictions), new Date(q.t * 1000));
    expect(r.serviciosEnRed).toBe(q.origin_points.length);
    expect(r.serviciosFueraDeRed).toBe(1);
    expect(r.detalle.map((c) => ({ cell: c.idHex, min_cost_ms: c.costoMs }))).toEqual(q.expected);
  });
});
