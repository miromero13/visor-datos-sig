"""Red vial y drenaje: lector del archivo de grafo v1, regla de `IdTramo` y lectura del `.osm.pbf`.

Los tramos se toman del archivo de grafo que escribe `alerta-build` (engine/alerta-core/FORMAT.md): así el
`IdTramo` es, por construcción, el mismo que usan la API, el navegador y la app. Para verificarlo, este
módulo reproduce en Python la partición del contrato de la red vial (sección 3) sobre el mismo `.osm.pbf`
y compara tramo por tramo (`verify_segments`). El drenaje (`RedDrenaje`) solo se escribe en SQL Server, así
que se lee del `.pbf` con la misma regla (`waterway=canal|drain|ditch`, `IdDrenaje = vía × 10 000 + parte`).
"""

from __future__ import annotations

import struct
from collections import Counter
from collections.abc import Iterable, Sequence
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np

PART_ID_FACTOR = 10_000  # IdTramo = OsmWayId × 10 000 + parte (contrato, sección 3)
MAGIC = b"ALERTAGR"
HEADER_BYTES = 104

# Contrato de la red vial, sección 2 (`alerta-build/src/tags.rs`).
DRIVABLE_CLASSES = frozenset(
    {
        "motorway",
        "trunk",
        "primary",
        "secondary",
        "tertiary",
        "unclassified",
        "residential",
        "living_street",
        "service",
    }
)
DRAIN_KINDS = {"canal": "Canal", "drain": "Drenaje", "ditch": "Zanja"}


def tramo_id(way_id: int, part: int) -> int:
    if not 0 <= part < PART_ID_FACTOR:
        raise ValueError(f"la vía {way_id} tiene más de {PART_ID_FACTOR} partes")
    if way_id <= 0:
        raise ValueError(f"ID de vía inválido: {way_id}")
    return way_id * PART_ID_FACTOR + part


def split_tramo_id(id_tramo: int) -> tuple[int, int]:
    """(OsmWayId, parte)."""
    return divmod(int(id_tramo), PART_ID_FACTOR)


def base_class(highway: str) -> str:
    return highway.removesuffix("_link")


def drivable_class(tags: dict[str, str]) -> str | None:
    cls = tags.get("highway")
    if cls is None or base_class(cls) not in DRIVABLE_CLASSES:
        return None
    if tags.get("access") in ("no", "private") or tags.get("area") == "yes":
        return None
    return cls


def is_backward(tags: dict[str, str]) -> bool:
    return tags.get("oneway") == "-1"


# --- Archivo de grafo v1 -----------------------------------------------------------------------------


@dataclass
class Graph:
    node_osm_id: np.ndarray
    node_lat_e7: np.ndarray
    node_lon_e7: np.ndarray
    offsets: np.ndarray
    targets: np.ndarray
    cost_ms: np.ndarray
    length_cm: np.ndarray
    segment_id: np.ndarray
    geom_offsets: np.ndarray
    geom_lat_e7: np.ndarray
    geom_lon_e7: np.ndarray
    osm_snapshot_unix: int
    source_sha256: str
    engine_version: str

    @property
    def node_count(self) -> int:
        return len(self.node_osm_id)

    @property
    def edge_count(self) -> int:
        return len(self.targets)


def read_graph(path: Path | str) -> Graph:
    data = Path(path).read_bytes()
    if len(data) < HEADER_BYTES or data[:8] != MAGIC:
        raise ValueError("no es un archivo de grafo de alerta-core (mágico distinto de ALERTAGR)")
    version, flags, n, m, g, reserved = struct.unpack_from("<6I", data, 8)
    if version != 1:
        raise ValueError(f"versión de formato no soportada: {version}")
    if flags or reserved:
        raise ValueError("campos reservados distintos de 0")
    (snapshot,) = struct.unpack_from("<q", data, 32)
    sha = data[40:72].hex()
    engine = data[72:104].split(b"\0", 1)[0].decode("utf-8")
    expected = HEADER_BYTES + 16 * n + 4 * (n + 1) + 20 * m + 4 * (m + 1) + 8 * g
    if len(data) != expected:
        raise ValueError(f"tamaño {len(data)} distinto del calculado {expected}")
    pos = HEADER_BYTES

    def take(dtype: str, count: int) -> np.ndarray:
        nonlocal pos
        arr = np.frombuffer(data, dtype=np.dtype(dtype), count=count, offset=pos)
        pos += arr.nbytes
        return arr

    gr = Graph(
        node_osm_id=take("<i8", n),
        node_lat_e7=take("<i4", n),
        node_lon_e7=take("<i4", n),
        offsets=take("<u4", n + 1),
        targets=take("<u4", m),
        cost_ms=take("<u4", m),
        length_cm=take("<u4", m),
        segment_id=take("<i8", m),
        geom_offsets=take("<u4", m + 1),
        geom_lat_e7=take("<i4", g),
        geom_lon_e7=take("<i4", g),
        osm_snapshot_unix=snapshot,
        source_sha256=sha,
        engine_version=engine,
    )
    if n and np.any(np.diff(gr.node_osm_id) <= 0):
        raise ValueError("node_osm_id no es estrictamente creciente")
    if gr.offsets[0] != 0 or gr.offsets[-1] != m or np.any(np.diff(gr.offsets.astype(np.int64)) < 0):
        raise ValueError("offsets inválidos")
    return gr


@dataclass(frozen=True)
class GraphSegment:
    id_tramo: int
    from_osm: int
    to_osm: int
    lat_e7: tuple[int, ...]  # geometría completa, extremos incluidos, en el sentido de la arista elegida
    lon_e7: tuple[int, ...]
    length_cm: int

    @property
    def node_pair(self) -> frozenset[int]:
        return frozenset((self.from_osm, self.to_osm))

    def coords_set_key(self) -> tuple:
        """Geometría sin sentido (la gemela guarda los mismos puntos invertidos)."""
        pts = tuple(zip(self.lat_e7, self.lon_e7, strict=True))
        return min(pts, pts[::-1])


def graph_segments(gr: Graph) -> dict[int, GraphSegment]:
    """Un registro por `IdTramo` (la primera arista que lo lleva, en orden CSR)."""
    src = np.repeat(np.arange(gr.node_count, dtype=np.int64), np.diff(gr.offsets.astype(np.int64)))
    out: dict[int, GraphSegment] = {}
    for e in range(gr.edge_count):
        sid = int(gr.segment_id[e])
        if sid in out:
            continue
        u, v = int(src[e]), int(gr.targets[e])
        a, b = int(gr.geom_offsets[e]), int(gr.geom_offsets[e + 1])
        lat = (int(gr.node_lat_e7[u]), *map(int, gr.geom_lat_e7[a:b]), int(gr.node_lat_e7[v]))
        lon = (int(gr.node_lon_e7[u]), *map(int, gr.geom_lon_e7[a:b]), int(gr.node_lon_e7[v]))
        out[sid] = GraphSegment(sid, int(gr.node_osm_id[u]), int(gr.node_osm_id[v]), lat, lon, int(gr.length_cm[e]))
    return out


# --- Partición del contrato (réplica de alerta-build/src/osm.rs) --------------------------------------


def runs(refs: Sequence[int], inside: Iterable[int] | dict) -> list[list[int]]:
    """Partes continuas de `refs` con nodos dentro del área, sin nodos consecutivos repetidos."""
    out: list[list[int]] = []
    cur: list[int] = []
    for r in refs:
        if r in inside:
            if not cur or cur[-1] != r:
                cur.append(r)
        else:
            if len(cur) >= 2:
                out.append(cur)
            cur = []
    if len(cur) >= 2:
        out.append(cur)
    return out


@dataclass(frozen=True)
class OsmSegment:
    id_tramo: int
    way_id: int
    from_osm: int
    to_osm: int
    nodes: tuple[int, ...]  # en sentido de circulación (oneway=-1 invertido)


def segment_ways(ways: Sequence[tuple[int, Sequence[int], dict[str, str]]], inside: dict) -> list[OsmSegment]:
    """Parte cada vía transitable en los nodos que aparecen dos o más veces (y en los extremos de parte).

    `ways`: (OsmWayId, refs, etiquetas) de vías transitables; `inside`: nodos dentro del área.
    La numeración de `parte` sigue a lo largo de todas las partes continuas de la vía, como alerta-build.
    """
    ordered = sorted(ways, key=lambda w: w[0])
    way_runs = [runs(refs, inside) for _, refs, _ in ordered]
    count: Counter[int] = Counter()
    for wr in way_runs:
        for r in wr:
            count.update(r)
    segs: list[OsmSegment] = []
    for (wid, _, tags), wr in zip(ordered, way_runs, strict=True):
        back = is_backward(tags)
        part = 0
        for run in wr:
            last = len(run) - 1
            start = 0
            for i in range(1, last + 1):
                if i != last and count[run[i]] < 2:
                    continue
                ids = run[start : i + 1]
                if back:
                    ids = ids[::-1]
                segs.append(OsmSegment(tramo_id(wid, part), wid, ids[0], ids[-1], tuple(ids)))
                part += 1
                start = i
    segs.sort(key=lambda s: s.id_tramo)
    return segs


@dataclass
class OsmData:
    nodes: dict[int, tuple[int, int]] = field(default_factory=dict)  # id -> (lat_e7, lon_e7), dentro del área
    roads: list[tuple[int, list[int], dict[str, str]]] = field(default_factory=list)
    drains: list[tuple[int, list[int], dict[str, str]]] = field(default_factory=list)
    flood_marks: list[dict] = field(default_factory=list)  # hazard=flooding / flood_prone=yes
    seconds: float = 0.0


def bbox_e7(bbox_wgs84: Sequence[float]) -> tuple[int, int, int, int]:
    """(oeste, sur, este, norte) en grados × 10⁷, redondeado como `Coord::from_degrees`."""
    w, s, e, n = bbox_wgs84
    return tuple(int(np.round(v * 1e7)) for v in (w, s, e, n))  # type: ignore[return-value]


def read_osm(pbf: Path | str, bbox_wgs84: Sequence[float]) -> OsmData:
    """Una pasada con pyosmium: vías transitables, drenaje y marcas de anegamiento dentro del área."""
    import time

    import osmium

    w, s, e, n = bbox_e7(bbox_wgs84)
    data = OsmData()
    t0 = time.monotonic()
    fp = (
        osmium.FileProcessor(str(pbf))
        .with_locations()
        .with_filter(osmium.filter.KeyFilter("highway", "waterway", "hazard", "flood_prone"))
    )
    for o in fp:
        if o.is_node():
            loc = o.location
            if loc.valid() and s <= loc.y <= n and w <= loc.x <= e:
                tags = dict(o.tags)
                if tags.get("hazard") == "flooding" or tags.get("flood_prone") == "yes":
                    data.flood_marks.append(
                        {"tipo": "nodo", "osm_id": o.id, "lat": loc.lat, "lon": loc.lon, "etiquetas": tags}
                    )
            continue
        if not o.is_way():
            continue
        refs: list[int] = []
        any_inside = False
        for nd in o.nodes:
            refs.append(nd.ref)
            loc = nd.location
            if loc.valid() and s <= loc.y <= n and w <= loc.x <= e:
                data.nodes[nd.ref] = (loc.y, loc.x)
                any_inside = True
        if not any_inside:
            continue
        tags = dict(o.tags)
        if tags.get("hazard") == "flooding" or tags.get("flood_prone") == "yes":
            pts = [data.nodes[r] for r in refs if r in data.nodes]
            data.flood_marks.append(
                {
                    "tipo": "via",
                    "osm_id": o.id,
                    "lat": float(np.mean([p[0] for p in pts])) / 1e7,
                    "lon": float(np.mean([p[1] for p in pts])) / 1e7,
                    "etiquetas": tags,
                }
            )
        if drivable_class(tags):
            data.roads.append((o.id, refs, tags))
        elif tags.get("waterway") in DRAIN_KINDS:
            data.drains.append((o.id, refs, tags))
    data.seconds = time.monotonic() - t0
    return data


def drain_parts(data: OsmData) -> list[dict]:
    """`RedDrenaje`: una fila por parte continua dentro del área (`IdDrenaje = vía × 10 000 + parte`)."""
    out = []
    for wid, refs, tags in data.drains:
        for k, run in enumerate(runs(refs, data.nodes)):
            out.append(
                {
                    "id": tramo_id(wid, k),
                    "way_id": wid,
                    "tipo": DRAIN_KINDS[tags["waterway"]],
                    "nombre": tags.get("name"),
                    "coords": [data.nodes[r] for r in run],
                }
            )
    out.sort(key=lambda d: d["id"])
    return out


def verify_segments(osm_segs: Sequence[OsmSegment], nodes: dict, graph: dict[int, GraphSegment]) -> dict:
    """Compara la réplica en Python con el archivo de grafo: IDs, nodos extremos y geometría."""
    py = {s.id_tramo: s for s in osm_segs}
    only_py = sorted(set(py) - set(graph))
    only_graph = sorted(set(graph) - set(py))
    common = sorted(set(py) & set(graph))
    bad_nodes, bad_geom = [], []
    for sid in common:
        s, g = py[sid], graph[sid]
        if frozenset((s.from_osm, s.to_osm)) != g.node_pair:
            bad_nodes.append(sid)
            continue
        pts = tuple(nodes[r] for r in s.nodes)
        if min(pts, pts[::-1]) != g.coords_set_key():
            bad_geom.append(sid)
    return {
        "tramos_grafo": len(graph),
        "tramos_replica_python": len(py),
        "ids_iguales": len(common),
        "solo_en_python": only_py[:20],
        "solo_en_grafo": only_graph[:20],
        "cantidad_solo_en_python": len(only_py),
        "cantidad_solo_en_grafo": len(only_graph),
        "extremos_distintos": bad_nodes[:20],
        "cantidad_extremos_distintos": len(bad_nodes),
        "geometria_distinta": bad_geom[:20],
        "cantidad_geometria_distinta": len(bad_geom),
        "coinciden_todos": not (only_py or only_graph or bad_nodes or bad_geom),
    }
