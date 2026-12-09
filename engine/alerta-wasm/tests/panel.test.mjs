// API propia del panel (Mesa de escenarios, PT-64) que no forma parte de la suite de
// equivalencia: `Graph.segmentGeometry` para dibujar los tramos del escenario.
//
//   cd engine/alerta-wasm
//   wasm-pack build --release --target web
//   node --test tests/*.test.mjs
import { describe, test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { loadPackages } from "./packages.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const fixturesDir =
  process.env.ALERTA_FIXTURES_DIR ?? join(here, "..", "..", "fixtures", "equivalence");
const fixture = (name) => JSON.parse(readFileSync(join(fixturesDir, `${name}.json`), "utf8"));
const same = (a, b) => a.lat_e7 === b.lat_e7 && a.lon_e7 === b.lon_e7;

/** ¿`line` (o su reverso) aparece como vértices consecutivos de `path`? */
function contains(path, line) {
  for (const l of [line, [...line].reverse()]) {
    for (let i = 0; i + l.length <= path.length; i += 1) {
      if (l.every((p, k) => same(p, path[i + k]))) return true;
    }
  }
  return false;
}

for (const { name, mod } of await loadPackages()) {
  const { Graph } = mod;
  describe(`${name} · segmentGeometry`, () => {
    test("cada tramo recorrido por una ruta entre nodos se dibuja con su geometría", () => {
      const doc = fixture("geometria");
      const g = Graph.fromBytes(readFileSync(join(fixturesDir, doc.graph)));
      let checked = 0;
      for (const q of doc.queries.filter((q) => q.kind === "route_nodes" && q.expected.status === "ok")) {
        const rs = g.restrictions(q.restrictions ?? [], q.t ?? 0);
        const r = g.routeNodes(q.from_osm, q.to_osm, q.algorithm, rs);
        rs.free();
        for (const t of r.traversed) {
          const lines = g.segmentGeometry(t.segment_id);
          assert.ok(lines.length >= 1, `tramo ${t.segment_id} sin geometría`);
          for (const line of lines) assert.ok(line.length >= 2);
          assert.ok(
            lines.some((line) => contains(r.geometry, line)),
            `${q.id}: la geometría del tramo ${t.segment_id} no está en la ruta`,
          );
          checked += 1;
        }
      }
      assert.ok(checked > 0);
      g.free();
    });

    test("un tramo de doble sentido se dibuja una sola vez", () => {
      const doc = fixture("dos_caminos");
      const g = Graph.fromBytes(readFileSync(join(fixturesDir, doc.graph)));
      const free = g.unrestricted();
      const r = g.routeNodes(50, 51, "dijkstra", free);
      const back = g.routeNodes(51, 50, "dijkstra", free);
      free.free();
      assert.equal(r.status, "ok");
      assert.equal(back.status, "ok");
      // El mismo tramo recorrido en los dos sentidos: una polilínea, no dos.
      const shared = r.segments.filter((s) => back.segments.includes(s));
      assert.ok(shared.length > 0);
      for (const s of shared) assert.equal(g.segmentGeometry(s).length, 1);
      g.free();
    });

    test("tramo desconocido: lista vacía; ID no entero: InvalidArgument", () => {
      const doc = fixture("dos_caminos");
      const g = Graph.fromBytes(readFileSync(join(fixturesDir, doc.graph)));
      assert.deepStrictEqual(g.segmentGeometry(987654321), []);
      assert.throws(() => g.segmentGeometry(60.5), { name: "AlertaError", code: "InvalidArgument" });
      g.free();
    });
  });
}
