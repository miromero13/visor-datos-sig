"""Regla de IdTramo, partición del contrato (réplica de alerta-build) y lector del archivo de grafo v1."""

import json
import struct

import numpy as np
import pytest

from alerta_analysis import cli, red


def test_tramo_id_rule_and_inverse():
    assert red.tramo_id(753413929, 1) == 7534139290001
    assert red.split_tramo_id(7534139290001) == (753413929, 1)
    assert red.tramo_id(5, 9999) == 59999
    with pytest.raises(ValueError, match="10000 partes"):
        red.tramo_id(5, 10_000)
    with pytest.raises(ValueError):
        red.tramo_id(0, 0)


def test_drivable_class_follows_contract():
    assert red.drivable_class({"highway": "residential"}) == "residential"
    assert red.drivable_class({"highway": "primary_link"}) == "primary_link"
    for tags in ({"highway": "footway"}, {"highway": "track"}, {"highway": "service", "access": "private"}):
        assert red.drivable_class(tags) is None
    assert red.drivable_class({"highway": "residential", "area": "yes"}) is None


def test_runs_cut_at_nodes_outside_and_drop_repeats():
    inside = {1, 2, 3, 5, 6}
    assert red.runs([1, 2, 2, 3, 4, 5, 6], inside) == [[1, 2, 3], [5, 6]]
    assert red.runs([1, 4, 5], inside) == []  # partes de un solo nodo no cuentan


def test_segment_ways_splits_on_shared_nodes_and_numbers_parts_across_runs():
    inside = {n: (0, 0) for n in (1, 2, 3, 4, 5, 10, 11)}
    ways = [
        (200, [10, 2, 11], {"highway": "residential"}),  # cruza la vía 100 en el nodo 2
        (100, [1, 2, 3, 99, 4, 5], {"highway": "primary"}),  # el nodo 99 está fuera del área
    ]
    segs = red.segment_ways(ways, inside)
    by_id = {s.id_tramo: s for s in segs}
    assert list(by_id) == sorted(by_id)
    assert by_id[1_000_000].nodes == (1, 2)
    assert by_id[1_000_001].nodes == (2, 3)
    assert by_id[1_000_002].nodes == (4, 5)  # la parte sigue contando después del corte
    assert by_id[2_000_000].nodes == (10, 2) and by_id[2_000_001].nodes == (2, 11)


def test_segment_ways_reverses_oneway_minus_one_and_splits_closed_loops():
    inside = {n: (0, 0) for n in (1, 2, 3, 4)}
    segs = red.segment_ways([(7, [1, 2, 3], {"highway": "service", "oneway": "-1"})], inside)
    assert [(s.from_osm, s.to_osm, s.nodes) for s in segs] == [(3, 1, (3, 2, 1))]
    loop = red.segment_ways([(8, [1, 2, 3, 4, 1], {"highway": "residential"})], inside)
    # El nodo 1 aparece dos veces (cierre): es nodo del grafo; los demás quedan como geometría.
    assert [s.nodes for s in loop] == [(1, 2, 3, 4, 1)]


def _write_graph(path, nodes, edges, snapshot=1796678495):
    """nodes: [(osm_id, lat_e7, lon_e7)] crecientes; edges: [(u, v, cost, len_cm, seg_id, [(lat, lon)])]."""
    n, m = len(nodes), len(edges)
    edges = sorted(edges, key=lambda e: (e[0], e[1], e[4]))
    geom = [p for e in edges for p in e[5]]
    head = b"ALERTAGR" + struct.pack("<6I", 1, 0, n, m, len(geom), 0) + struct.pack("<q", snapshot)
    head += bytes(range(32)) + b"0.1.0".ljust(32, b"\0")
    offsets = np.searchsorted([e[0] for e in edges], np.arange(n + 1), side="left").astype("<u4")
    goff = np.concatenate([[0], np.cumsum([len(e[5]) for e in edges])]).astype("<u4")
    body = b"".join(
        [
            np.array([x[0] for x in nodes], "<i8").tobytes(),
            np.array([x[1] for x in nodes], "<i4").tobytes(),
            np.array([x[2] for x in nodes], "<i4").tobytes(),
            offsets.tobytes(),
            np.array([e[1] for e in edges], "<u4").tobytes(),
            np.array([e[2] for e in edges], "<u4").tobytes(),
            np.array([e[3] for e in edges], "<u4").tobytes(),
            np.array([e[4] for e in edges], "<i8").tobytes(),
            goff.tobytes(),
            np.array([p[0] for p in geom], "<i4").tobytes(),
            np.array([p[1] for p in geom], "<i4").tobytes(),
        ]
    )
    path.write_bytes(head + body)
    return path


def test_read_graph_and_one_segment_per_id(tmp_path):
    nodes = [(10, -177800000, -631800000), (20, -177810000, -631790000), (30, -177820000, -631780000)]
    mid = [(-177805000, -631795000)]
    edges = [
        (0, 1, 100, 200, 50001, mid),  # doble sentido: dos aristas con el mismo IdTramo
        (1, 0, 100, 200, 50001, mid[::-1]),
        (1, 2, 50, 100, 60000, []),  # sentido único
    ]
    gr = red.read_graph(_write_graph(tmp_path / "g.graph", nodes, edges))
    assert (gr.node_count, gr.edge_count) == (3, 3)
    assert gr.engine_version == "0.1.0" and gr.osm_snapshot_unix == 1796678495
    segs = red.graph_segments(gr)
    assert sorted(segs) == [50001, 60000]
    s = segs[50001]
    assert s.node_pair == frozenset({10, 20}) and len(s.lat_e7) == 3 and s.length_cm == 200
    assert red.split_tramo_id(50001) == (5, 1)


def test_read_graph_rejects_bad_files(tmp_path):
    p = tmp_path / "x.graph"
    p.write_bytes(b"NOTGRAPH" + bytes(200))
    with pytest.raises(ValueError, match="ALERTAGR"):
        red.read_graph(p)
    good = _write_graph(tmp_path / "g.graph", [(1, 0, 0), (2, 10, 10)], [(0, 1, 1, 1, 10000, [])])
    p.write_bytes(good.read_bytes() + b"\0")
    with pytest.raises(ValueError, match="tamaño"):
        red.read_graph(p)


def test_verify_segments_detects_id_node_and_geometry_differences(tmp_path):
    nodes = {1: (0, 0), 2: (0, 10), 3: (0, 20), 4: (5, 5)}
    gnodes = [(1, 0, 0), (2, 0, 10), (3, 0, 20)]
    gfile = _write_graph(tmp_path / "g.graph", gnodes, [(0, 1, 1, 1, 10000, []), (1, 2, 1, 1, 10001, [])])
    graph = red.graph_segments(red.read_graph(gfile))
    ok = red.segment_ways([(1, [1, 2, 3], {"highway": "primary"}), (9, [2, 9], {"highway": "service"})], nodes)
    # La vía 9 sale del área enseguida (nodo 9 fuera): no aporta tramos, pero hace de 2 un nodo compartido.
    assert red.verify_segments(ok, nodes, graph)["coinciden_todos"] is False  # 2 no se comparte: 1 solo tramo
    ok = red.segment_ways([(1, [1, 2, 3], {"highway": "primary"}), (9, [2, 4], {"highway": "service"})], nodes)
    rep = red.verify_segments([s for s in ok if s.way_id == 1], nodes, graph)
    assert rep["coinciden_todos"] is True and rep["ids_iguales"] == 2
    bent = dict(nodes) | {2: (1, 10)}
    assert red.verify_segments([s for s in ok if s.way_id == 1], bent, graph)["cantidad_geometria_distinta"] == 2


def test_drain_parts_use_same_id_rule():
    data = red.OsmData(nodes={1: (0, 0), 2: (0, 1), 4: (0, 3), 5: (0, 4)})
    data.drains = [(42, [1, 2, 3, 4, 5], {"waterway": "canal", "name": "Canal Isuto"})]
    parts = red.drain_parts(data)
    assert [p["id"] for p in parts] == [420000, 420001]
    assert parts[0]["tipo"] == "Canal" and parts[0]["coords"] == [(0, 0), (0, 1)]


def test_bbox_e7_rounds_like_alerta_core():
    assert red.bbox_e7((-63.24, -17.86, -63.10, -17.72)) == (-632400000, -178600000, -631000000, -177200000)


def test_real_graph_matches_manifest_if_cached():
    """Archivo real de alerta-build (L10): se omite si la caché no existe (CI)."""
    path = cli.osm_cache_dir() / "santa-cruz.graph"
    manifest = path.with_name("santa-cruz.graph.manifest.json")
    if not path.exists() or not manifest.exists():
        pytest.skip(f"sin caché de alerta-build en {path.parent}")
    man = json.loads(manifest.read_text())
    gr = red.read_graph(path)
    segs = red.graph_segments(gr)
    assert gr.node_count == man["graph"]["nodes"] and gr.edge_count == man["graph"]["edges"]
    assert len(segs) == man["counts"]["segments"]
    assert gr.source_sha256 == man["source"]["sha256"]
    for sid, s in list(segs.items())[:200]:
        way, part = red.split_tramo_id(sid)
        assert way > 0 and 0 <= part < red.PART_ID_FACTOR and s.from_osm != 0
