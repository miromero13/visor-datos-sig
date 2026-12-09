/**
 * Stand-in for the alerta-core WebAssembly package (`alerta-wasm`, `--target web`) in jsdom tests. It records every
 * call; routing is a fixed toy network: segment 11 is the direct way, 12 the detour, both blocked → SinRuta.
 * The real package is exercised by `src/Infrastructure/Engine/motorEscenarios.wasm.test.mjs`.
 */
interface Coord { lat_e7: number; lon_e7: number }
interface Item { segment_id: number; kind: string; factor_permille?: number; desde: number; hasta: number }

const c = (lat: number, lon: number): Coord => ({ lat_e7: Math.round(lat * 1e7), lon_e7: Math.round(lon * 1e7) });
export const SEGMENTOS = new Map<number, Coord[][]>([
  [11, [[c(-17.7834, -63.1821), c(-17.79, -63.17)]]],
  [12, [[c(-17.7834, -63.1821), c(-17.80, -63.19), c(-17.79, -63.17)]]],
  [13, [[c(-17.77, -63.16), c(-17.771, -63.161)]]],
]);

export const core = {
  loads: 0,
  failLoad: false,
  nodeCount: 30056,
  edgeCount: 74871,
  restrictions: [] as FakeRestrictions[],
  routeCalls: [] as Array<{ from: Coord; to: Coord; maxSnapCm: number; algorithm: string; restrictions: FakeRestrictions }>,
  accessCalls: [] as Array<{ ids: number[]; points: Coord[]; maxSnapCm: number; resolution: number; restrictions: FakeRestrictions }>,
  graphs: [] as FakeGraph[],
};

export function resetCore() {
  core.loads = 0;
  core.failLoad = false;
  core.nodeCount = 30056;
  core.edgeCount = 74871;
  core.restrictions = [];
  core.routeCalls = [];
  core.accessCalls = [];
  core.graphs = [];
}

export class FakeRestrictions {
  freed = false;
  constructor(public items: Item[], public t: number) {}
  free() { this.freed = true; }
  unknownSegments() { return this.items.filter((item) => !SEGMENTOS.has(item.segment_id)).map((item) => item.segment_id); }
  blocks(id: number) { return this.items.some((item) => item.segment_id === id && item.kind === "Bloqueo" && item.desde <= this.t && this.t < item.hasta); }
}

export class FakeGraph {
  freed = false;
  bytes: Uint8Array;
  private constructor(bytes: Uint8Array) { this.bytes = bytes; }
  static fromBytes(bytes: Uint8Array) {
    core.loads += 1;
    if (core.failLoad) throw Object.assign(new Error("archivo de grafo inválido"), { name: "AlertaError", code: "FormatError" });
    const g = new FakeGraph(bytes);
    core.graphs.push(g);
    return g;
  }
  free() { this.freed = true; }
  info() {
    return { format_version: 1, node_count: core.nodeCount, edge_count: core.edgeCount, osm_snapshot_unix: 1796678495, source_sha256: "cd".repeat(32), engine_version: "0.1.0" };
  }
  unrestricted() { return new FakeRestrictions([], 0); }
  restrictions(items: Item[], t: number) {
    for (const item of items) if (item.kind === "Penalizacion" && (item.factor_permille ?? 0) < 1000) throw Object.assign(new Error("factor"), { name: "AlertaError", code: "InvalidRestriction" });
    const r = new FakeRestrictions(items, t);
    core.restrictions.push(r);
    return r;
  }
  snap(point: Coord, maxDistanceCm: number) {
    if (point.lat_e7 > -170_000_000) return { status: "FueraDeRed", nearest_cm: null };
    const id = point.lon_e7 > -631_750_000 ? 13 : point.lat_e7 < -177_950_000 ? 12 : 11;
    return { status: "ok", segment_id: id, edge_from_osm: 1, edge_to_osm: 2, offset_cm: 10, distance_cm: Math.min(1234, maxDistanceCm), snapped: point };
  }
  segmentGeometry(id: number) { return SEGMENTOS.get(id) ?? []; }
  routePoints(from: Coord, to: Coord, maxSnapCm: number, algorithm: string, restrictions: FakeRestrictions) {
    core.routeCalls.push({ from, to, maxSnapCm, algorithm, restrictions });
    if (from.lat_e7 > -170_000_000) return { status: "OrigenFueraDeRed", nearest_cm: 98765 };
    if (to.lat_e7 > -170_000_000) return { status: "DestinoFueraDeRed", nearest_cm: null };
    const via = !restrictions.blocks(11) ? 11 : !restrictions.blocks(12) ? 12 : null;
    if (via === null) return { status: "SinRuta" };
    const geometry = SEGMENTOS.get(via)![0];
    return { status: "ok", nodes_osm: [1, 2], segments: [via], start: null, end: null, cost_ms: via === 11 ? 90_000 : 150_000, length_cm: via === 11 ? 150_000 : 260_000, geometry, traversed: [{ segment_id: via, from_osm: 1, to_osm: 2 }] };
  }
  accessibility(ids: number[], points: Coord[], maxSnapCm: number, resolution: number, restrictions: FakeRestrictions) {
    core.accessCalls.push({ ids, points, maxSnapCm, resolution, restrictions });
    const blocked = restrictions.blocks(11);
    return [
      { cell: "898b221a42fffff", min_cost_ms: 60_000 },
      { cell: "898b221a43fffff", min_cost_ms: blocked ? null : 120_000 },
    ];
  }
}

export const alertaCoreMock = { Graph: FakeGraph };
