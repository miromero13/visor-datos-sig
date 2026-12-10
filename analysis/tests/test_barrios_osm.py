"""Pruebas offline del comando que prepara la carga; no abre una conexión SQL."""

import json
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from pathlib import Path

import pytest

ANALYSIS = Path(__file__).resolve().parents[1]
PBF = "a" * 64
GRAFO = "b" * 64
FECHA = "2026-12-07T21:21:35Z"
NOMBRE = "  Ñandú 🏘️ O'Connor $(Ruta)\nGO  "
ID = 9007199254740993  # No pasa por float ni por un parser JavaScript.
CLASES = ("suburb", "neighbourhood", "quarter")


def feature(osm_id, clase, lon=-63.24, lat=-17.72):
    return {
        "type": "Feature",
        "geometry": {"type": "Point", "coordinates": [lon, lat]},
        "properties": {"osmTipo": "N", "osmId": osm_id, "place": clase, "nombre": NOMBRE},
    }


@pytest.fixture
def artifacts():
    with TemporaryDirectory(prefix="barrios-osm-test-") as tmp:
        yield Path(tmp)


def sidecar():
    return {
        "type": "FeatureCollection",
        "formatVersion": 1,
        "sha256Pbf": PBF,
        "fuente": "© colaboradores de OpenStreetMap (ODbL)",
        "fechaFuente": FECHA,
        "origenFechaFuente": "pbf-header",
        "bbox": [-63.24, -17.86, -63.1, -17.72],
        "conteo": dict.fromkeys(CLASES, 1),
        "features": [feature(ID + i, clase) for i, clase in enumerate(CLASES)],
    }


def manifest():
    return {
        "formatVersion": 1,
        "graph": {"sha256": GRAFO},
        "source": {"sha256": PBF, "snapshotUtc": FECHA, "snapshotOrigin": "pbf-header"},
        "bbox": {"west": -63.24, "south": -17.86, "east": -63.1, "north": -17.72},
    }


def prepare(root, places, graph=None, *, raw=None):
    sidecar_file = root / "santa-cruz.graph.places.geojson"
    manifest_file = root / "santa-cruz.graph.manifest.json"
    if raw is not None or places is not None:
        sidecar_file.write_text(raw if raw is not None else json.dumps(places), encoding="utf-8")
    manifest_file.write_text(json.dumps(manifest() if graph is None else graph), encoding="utf-8")
    before = {p.name: p.read_bytes() for p in root.iterdir()}
    result = subprocess.run(
        [sys.executable, "-B", "-m", "alerta_analysis.barrios_osm", str(sidecar_file), str(manifest_file)],
        cwd=ANALYSIS,
        capture_output=True,
        text=True,
        check=False,
    )
    assert {p.name: p.read_bytes() for p in root.iterdir()} == before
    return result


def rejected(result, detail):
    assert (result.returncode, result.stdout, result.stderr) == (2, "", f"barrios-osm: {detail}\n")


def test_prepares_exact_node_ids_names_categories_and_identity(artifacts):
    result = prepare(artifacts, sidecar())
    assert (result.returncode, result.stderr) == (0, "")
    sql = result.stdout
    assert f"@PbfEsperado VARCHAR(64) = '{PBF}'" in sql
    assert f"@GrafoEsperado CHAR(64) = '{GRAFO}'" in sql
    assert f"@FechaEsperada DATETIME2(0) = CONVERT(DATETIME2(0), '{FECHA[:-1]}', 126)" in sql
    assert "@Oeste INT = -632400000, @Sur INT = -178600000, @Este INT = -631000000, @Norte INT = -177200000" in sql
    assert "@Suburb BIGINT = 1, @Neighbourhood BIGINT = 1, @Quarter BIGINT = 1" in sql
    rows = re.findall(r"\(([0-9]+), '([a-z]+)', CONVERT\(NVARCHAR\(MAX\), 0x([0-9a-f]+)\), (-?\d+), (-?\d+)\)", sql)
    assert [(int(id_), cls, bytes.fromhex(name).decode("utf-16-le"), int(x), int(y)) for id_, cls, name, x, y in rows] == [
        (ID + i, cls, NOMBRE, -632400000, -177200000) for i, cls in enumerate(CLASES)
    ]
    assert NOMBRE not in sql and "$(Ruta)" not in sql
    assert sql == prepare(artifacts, sidecar()).stdout


def test_explicit_empty_is_preparable_but_missing_sidecar_is_not(artifacts):
    rejected(prepare(artifacts, None), "falta el sidecar; generá el grafo con --places")
    result = prepare(artifacts, sidecar() | {"features": [], "conteo": dict.fromkeys(CLASES, 0)})
    assert (result.returncode, result.stderr) == (0, "")
    assert "@Suburb BIGINT = 0, @Neighbourhood BIGINT = 0, @Quarter BIGINT = 0" in result.stdout
    assert "INSERT #BarriosCarga" not in result.stdout
    assert "'Vacio'" in result.stdout


@pytest.mark.parametrize(
    ("change", "detail"),
    [
        ({"type": "Collection"}, "sidecar: se esperaba FeatureCollection de formato 1"),
        ({"formatVersion": True}, "sidecar: se esperaba FeatureCollection de formato 1"),
        ({"fechaFuente": "2026-02-30T21:21:35Z"}, "sidecar: fechaFuente no es una fecha UTC válida"),
        ({"origenFechaFuente": "option"}, "sidecar y manifiesto no coinciden en PBF, fecha u origen"),
        ({"sha256Pbf": "c" * 64}, "sidecar y manifiesto no coinciden en PBF, fecha u origen"),
        ({"bbox": [-63.25, -17.86, -63.1, -17.72]}, "sidecar y manifiesto no coinciden en bbox"),
        ({"bbox": [-63.24, -17.72, -63.1, -17.86]}, "sidecar: bbox inválido"),
        ({"features": None}, "sidecar: falta la lista features"),
        ({"features": []}, "sidecar: conteo no coincide con features"),
        ({"conteo": {"suburb": 1, "neighbourhood": 1}}, "sidecar: conteo inválido"),
        ({"conteo": dict.fromkeys(CLASES, True)}, "sidecar: conteo inválido"),
    ],
)
def test_rejects_invalid_collection_or_wrong_sidecar_identity(artifacts, change, detail):
    rejected(prepare(artifacts, sidecar() | change), detail)


@pytest.mark.parametrize(
    ("changes", "detail"),
    [
        ({"graph": {"sha256": "b" * 63}}, "manifiesto: SHA-256 de grafo inválido"),
        ({"source": []}, "manifiesto: falta source"),
    ],
)
def test_rejects_invalid_manifest(artifacts, changes, detail):
    rejected(prepare(artifacts, sidecar(), manifest() | changes), detail)


@pytest.mark.parametrize(
    ("change", "detail"),
    [
        ({"geometry": {"type": "LineString", "coordinates": [-63.2, -17.8]}}, "se esperaba un Point [lon, lat]"),
        ({"geometry": {"type": "Point", "coordinates": [-63.2, -17.8, 12]}}, "se esperaba un Point [lon, lat]"),
        ({"geometry": {"type": "Point", "coordinates": [-17.8, -63.2]}}, "punto inválido o fuera de bbox"),
        ({"geometry": {"type": "Point", "coordinates": [True, -17.8]}}, "punto inválido o fuera de bbox"),
        ({"geometry": {"type": "Point", "coordinates": [-63.12345678, -17.8]}}, "punto inválido o fuera de bbox"),
        ({"properties": {"osmTipo": "W", "osmId": ID, "place": "suburb", "nombre": NOMBRE}}, "se esperaba un nodo OSM"),
        ({"properties": {"osmTipo": "N", "osmId": 2**63, "place": "suburb", "nombre": NOMBRE}}, "osmId inválido"),
        ({"properties": {"osmTipo": "N", "osmId": True, "place": "suburb", "nombre": NOMBRE}}, "osmId inválido"),
        ({"properties": {"osmTipo": "N", "osmId": ID, "place": "village", "nombre": NOMBRE}}, "place inválido"),
        ({"properties": {"osmTipo": "N", "osmId": ID, "place": "suburb", "nombre": "\t \u2003"}}, "nombre inválido"),
    ],
)
def test_rejects_invalid_points_and_properties(artifacts, change, detail):
    places = sidecar()
    places["features"][0].update(change)
    rejected(prepare(artifacts, places), f"features[0]: {detail}")


def test_rejects_duplicate_and_unsorted_ids(artifacts):
    places = sidecar()
    places["features"][1]["properties"]["osmId"] = ID
    rejected(prepare(artifacts, places), "features[1]: osmId repetido o fuera de orden")
    places["features"][1]["properties"]["osmId"] = ID - 1
    rejected(prepare(artifacts, places), "features[1]: osmId repetido o fuera de orden")


@pytest.mark.parametrize("raw", ["{", '{"type": 1, "type": 2}', '{"bbox": [NaN]}'])
def test_rejects_malformed_json(artifacts, raw):
    rejected(prepare(artifacts, None, raw=raw), "sidecar: JSON inválido")


REPO = ANALYSIS.parent
WRITES = re.compile(r"\b(INSERT|UPDATE|DELETE|MERGE|TRUNCATE|DROP)\b", re.IGNORECASE)


def sql_code(path):
    # Quita comentarios de línea para revisar solo las sentencias.
    return re.sub(r"--[^\n]*", "", path.read_text(encoding="utf-8"))


def test_schema_is_additive_idempotent_and_has_no_seed_data():
    code = sql_code(REPO / "ScriptDatabase" / "26_Barrios_Osm.sql")
    assert WRITES.findall(code) == []
    tables = re.findall(r"CREATE TABLE dbo\.(\w+)", code)
    assert tables == ["BarriosOsmCarga", "BarriosOsm"]
    for table in tables:
        assert f"IF OBJECT_ID(N'dbo.{table}', N'U') IS NULL" in code
    assert "PRIMARY KEY CLUSTERED (IdInstantanea, OsmId)" in code
    assert "REFERENCES dbo.InstantaneasOsm(IdInstantanea)" in code


def test_template_only_writes_the_confirmed_active_snapshot():
    code = sql_code(ANALYSIS / "sql" / "barrios_osm.sql")
    writes = [w.upper() for w in WRITES.findall(code)]
    assert "DELETE" not in writes and "MERGE" not in writes and "TRUNCATE" not in writes and "DROP" not in writes
    assert re.findall(r"UPDATE dbo\.\w+ SET [^\n]*", code) == [
        "UPDATE dbo.BarriosOsmCarga SET SumaGrafo = @GrafoEsperado WHERE IdInstantanea = @IdInstantanea;"
    ]
    assert re.findall(r"INSERT dbo\.(\w+)", code) == ["BarriosOsmCarga", "BarriosOsm"]
    assert "FROM dbo.ArchivosGrafo WITH (UPDLOCK, HOLDLOCK)\n    WHERE Vigente = 1;" in code
    begin, commit = code.index("BEGIN TRANSACTION;"), code.index("COMMIT TRANSACTION;")
    assert all(begin < m.start() < commit for m in re.finditer(r"(INSERT|UPDATE) dbo\.", code))
    assert code.count("/* BARRIOS_OSM_DATOS */") == 1
