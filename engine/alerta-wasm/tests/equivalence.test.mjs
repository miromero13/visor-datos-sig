// Suite de equivalencia V38 (PT-61) para el paquete WebAssembly.
//
// Carga cada `.graph` de `engine/fixtures/equivalence/` con `alerta-wasm` y exige que
// cada consulta reproduzca exactamente su `expected` (la referencia es la prueba de
// Rust). Corre sobre cada paquete disponible (`tests/packages.mjs`): `pkg-node/`
// (`--target nodejs`) y `pkg/` (`--target web`, el del panel).
//
//   cd engine/alerta-wasm
//   wasm-pack build --release --target web                       # pkg/
//   wasm-pack build --release --target nodejs --out-dir pkg-node # opcional
//   node --test tests/equivalence.test.mjs
import { describe, test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { loadPackages } from "./packages.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const fixturesDir =
  process.env.ALERTA_FIXTURES_DIR ?? join(here, "..", "..", "fixtures", "equivalence");

const documents = readdirSync(fixturesDir)
  .filter((f) => f.endsWith(".json"))
  .sort()
  .map((f) => [f, JSON.parse(readFileSync(join(fixturesDir, f), "utf8"))]);

for (const { name, mod } of await loadPackages()) {
  const { Graph, dbscan, version } = mod;
  describe(name, () => {
    const graphs = new Map();
    function graphFor(doc) {
      if (!graphs.has(doc.graph)) {
        graphs.set(doc.graph, Graph.fromBytes(readFileSync(join(fixturesDir, doc.graph))));
      }
      return graphs.get(doc.graph);
    }

    const routeStates = ["ok", "SinRuta", "OrigenFueraDeRed", "DestinoFueraDeRed"];
    function route(r) {
      assert.ok(routeStates.includes(r.status), `estado inesperado ${r.status}`);
      return r;
    }

    function run(g, q) {
      const rs = g.restrictions(q.restrictions ?? [], q.t ?? 0);
      try {
        switch (q.kind) {
          case "route_nodes":
            return route(g.routeNodes(q.from_osm, q.to_osm, q.algorithm, rs));
          case "route_points":
            return route(g.routePoints(q.from, q.to, q.max_snap_cm, q.algorithm, rs));
          case "snap":
            return g.snap(q.point, q.max_distance_cm);
          case "accessibility":
            assert.equal(q.resolution, 9);
            return g.accessibility(q.origins_osm, q.origin_points ?? [], q.max_snap_cm ?? 0, q.resolution, rs);
          case "dbscan":
            return dbscan(q.points, q.eps_m, q.min_points);
          default:
            throw new Error(`consulta desconocida ${q.kind}`);
        }
      } finally {
        rs.free();
      }
    }

    let replayed = 0;
    for (const [file, doc] of documents) {
      for (const q of doc.queries) {
        test(`${file} / ${q.id}`, () => {
          assert.deepStrictEqual(run(graphFor(doc), q), q.expected);
          replayed += 1;
        });
      }
    }

    test("la suite cubre todos los casos versionados", () => {
      assert.equal(documents.length, 4);
      const total = documents.reduce((n, [, d]) => n + d.queries.length, 0);
      assert.ok(total >= 40, `solo ${total} consultas`);
      for (const [, doc] of documents) {
        const bytes = readFileSync(join(fixturesDir, doc.graph));
        assert.equal(bytes.length, doc.graph_bytes);
        const g = Graph.fromBytes(bytes);
        const info = g.info();
        assert.equal(info.format_version, doc.format_version);
        assert.equal(info.engine_version, "test");
        assert.equal(info.source_sha256, "ab".repeat(32));
        g.free();
      }
      assert.ok(version().length > 0);
    });

    test("contrato: errores explícitos y estados", () => {
      const [, two] = documents.find(([f]) => f === "dos_caminos.json");
      const [, grid] = documents.find(([f]) => f === "grilla.json");
      assert.throws(() => Graph.fromBytes(new Uint8Array([1, 2, 3])), { name: "AlertaError", code: "FormatError" });
      const g = graphFor(two);
      const free = g.unrestricted();
      assert.throws(() => g.routeNodes(50, 999999, "dijkstra", free), { code: "UnknownNode" });
      assert.throws(() => g.routeNodes(50, 51, "bfs", free), { code: "InvalidArgument" });
      assert.throws(() => g.routeNodes(50.5, 51, "dijkstra", free), { code: "InvalidArgument" });
      assert.throws(
        () => g.restrictions([{ segment_id: 60, kind: "Penalizacion", factor_permille: 999, desde: 0, hasta: 10 }], 5),
        { code: "InvalidRestriction" },
      );
      const rs = g.restrictions(
        [
          { segment_id: 60, kind: "Bloqueo", desde: 0, hasta: 10 },
          { segment_id: 777, kind: "Bloqueo", desde: 0, hasta: 10 },
        ],
        5,
      );
      assert.deepStrictEqual(rs.unknownSegments(), [777]);
      const other = Graph.fromBytes(readFileSync(join(fixturesDir, two.graph)));
      assert.throws(() => other.routeNodes(50, 51, "dijkstra", rs), { code: "GraphMismatch" });
      // El objeto de restricciones sigue utilizable después de pasarlo (no se consume).
      assert.equal(g.routeNodes(50, 51, "astar", rs).status, "ok");
      assert.ok(!g.routeNodes(50, 51, "astar", rs).segments.includes(60));

      const gg = graphFor(grid);
      const far = { lat_e7: -170_000_000, lon_e7: -630_000_000 };
      const near = { lat_e7: -177_800_200, lon_e7: -631_796_000 };
      const gfree = gg.unrestricted();
      const nearest = gg.snap(far, 5000).nearest_cm;
      assert.equal(typeof nearest, "number");
      assert.deepStrictEqual(gg.routePoints(far, near, 5000, "dijkstra", gfree), { status: "OrigenFueraDeRed", nearest_cm: nearest });
      assert.deepStrictEqual(gg.routePoints(near, far, 5000, "dijkstra", gfree), { status: "DestinoFueraDeRed", nearest_cm: nearest });
      assert.deepStrictEqual(gg.routePoints(near, near, 5000, "astar", gfree).geometry, [gg.snap(near, 5000).snapped]);
      assert.equal(gg.snap(far, 5000).status, "FueraDeRed");
      assert.throws(() => gg.snap({ lat_e7: 950_000_000, lon_e7: 0 }, 5000), { code: "InvalidCoord" });
      assert.throws(() => gg.accessibility([], [far], 5000, 9, gfree), { code: "FueraDeRed" });
      assert.throws(() => gg.accessibility([1], [], 0, 16, gfree), { code: "InvalidArgument" });
    });
  });
}
