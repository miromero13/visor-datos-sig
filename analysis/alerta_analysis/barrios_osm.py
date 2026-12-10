"""Prepara sin conexión un lote SQL a partir de los lugares del grafo (T64, D5)."""

import argparse
import json
import re
import sys
from collections import Counter
from datetime import datetime
from decimal import Decimal, DecimalException
from itertools import batched
from pathlib import Path

CLASES = ("suburb", "neighbourhood", "quarter")
FUENTE = "© colaboradores de OpenStreetMap (ODbL)"
ESCALA = 10_000_000
SQL = Path(__file__).resolve().parents[1] / "sql" / "barrios_osm.sql"
MARCADOR = "/* BARRIOS_OSM_DATOS */"


class CargaError(ValueError):
    """Los artefactos no permiten preparar una carga segura."""


def _objeto(pares: list[tuple]) -> dict:
    datos = dict(pares)
    if len(datos) != len(pares):
        raise ValueError("clave JSON repetida")
    return datos


def _constante_invalida(valor: str) -> None:
    raise ValueError(valor)


def _leer(path: Path, etiqueta: str, faltante: str) -> dict:
    try:
        datos = json.loads(
            path.read_text(encoding="utf-8"),
            parse_float=Decimal,
            parse_constant=_constante_invalida,
            object_pairs_hook=_objeto,
        )
    except FileNotFoundError as exc:
        raise CargaError(faltante) from exc
    except OSError as exc:
        raise CargaError(f"{etiqueta}: no se pudo leer el archivo") from exc
    except (ValueError, DecimalException, RecursionError) as exc:
        raise CargaError(f"{etiqueta}: JSON inválido") from exc
    if not isinstance(datos, dict):
        raise CargaError(f"{etiqueta}: se esperaba un objeto JSON")
    return datos


def _entero(valor: object, min_: int, max_: int) -> bool:
    return type(valor) is int and min_ <= valor <= max_


def _sha256(valor: object, etiqueta: str) -> str:
    if not isinstance(valor, str) or not re.fullmatch(r"[0-9a-f]{64}", valor):
        raise CargaError(f"{etiqueta} inválido")
    return valor


def _e7(valor: object, limite: int, mensaje: str) -> int:
    if isinstance(valor, Decimal) or type(valor) is int:
        if -limite <= valor <= limite:
            exacto = Decimal(valor).quantize(Decimal("0.0000001"))
            if exacto == valor:
                return int(exacto * ESCALA)
    raise CargaError(mensaje)


def _bbox(valores: object, etiqueta: str) -> tuple[int, int, int, int]:
    mensaje = f"{etiqueta}: bbox inválido"
    if not isinstance(valores, list) or len(valores) != 4:
        raise CargaError(mensaje)
    w, s, e, n = (_e7(v, limite, mensaje) for v, limite in zip(valores, (180, 90, 180, 90), strict=True))
    if w > e or s > n:
        raise CargaError(mensaje)
    return w, s, e, n


def _nombre_hex(nombre: object, campo: str) -> str:
    # Rust str::trim usa Unicode White_Space; Python considera blancos también U+001C–U+001F.
    if isinstance(nombre, str) and any(not c.isspace() or "\x1c" <= c <= "\x1f" for c in nombre):
        try:
            return nombre.encode("utf-16-le").hex()
        except UnicodeEncodeError:
            pass
    raise CargaError(f"{campo}: nombre inválido")


def _fila(feature: object, indice: int, bbox: tuple[int, int, int, int]) -> tuple[int, str, str, int, int]:
    campo = f"features[{indice}]"
    if not isinstance(feature, dict) or feature.get("type") != "Feature":
        raise CargaError(f"{campo}: se esperaba una Feature")
    geom = feature.get("geometry")
    coords = geom.get("coordinates") if isinstance(geom, dict) and geom.get("type") == "Point" else None
    if not isinstance(coords, list) or len(coords) != 2:
        raise CargaError(f"{campo}: se esperaba un Point [lon, lat]")
    mensaje = f"{campo}: punto inválido o fuera de bbox"
    lon, lat = _e7(coords[0], 180, mensaje), _e7(coords[1], 90, mensaje)
    w, s, e, n = bbox
    if not (w <= lon <= e and s <= lat <= n):
        raise CargaError(mensaje)

    props = feature.get("properties")
    if not isinstance(props, dict) or props.get("osmTipo") != "N":
        raise CargaError(f"{campo}: se esperaba un nodo OSM")
    osm_id, clase = props.get("osmId"), props.get("place")
    if not _entero(osm_id, -(2**63), 2**63 - 1):
        raise CargaError(f"{campo}: osmId inválido")
    if clase not in CLASES:
        raise CargaError(f"{campo}: place inválido")
    return osm_id, clase, _nombre_hex(props.get("nombre"), campo), lon, lat


def preparar(sidecar: Path, manifiesto: Path) -> str:
    lugares = _leer(sidecar, "sidecar", "falta el sidecar; generá el grafo con --places")
    meta = _leer(manifiesto, "manifiesto", "falta el manifiesto de alerta-build")
    if lugares.get("type") != "FeatureCollection" or not _entero(lugares.get("formatVersion"), 1, 1):
        raise CargaError("sidecar: se esperaba FeatureCollection de formato 1")
    if not _entero(meta.get("formatVersion"), 1, 1):
        raise CargaError("manifiesto: se esperaba formato de grafo 1")
    if lugares.get("fuente") != FUENTE:
        raise CargaError("sidecar: fuente OSM/ODbL inválida")
    pbf = _sha256(lugares.get("sha256Pbf"), "sidecar: SHA-256 de PBF")
    fecha = lugares.get("fechaFuente")
    try:
        if not isinstance(fecha, str) or not re.fullmatch(r"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z", fecha):
            raise ValueError
        datetime.fromisoformat(fecha)
    except ValueError as exc:
        raise CargaError("sidecar: fechaFuente no es una fecha UTC válida") from exc
    origen = lugares.get("origenFechaFuente")
    if origen not in ("pbf-header", "option"):
        raise CargaError("sidecar: origenFechaFuente inválido")
    source = meta.get("source")
    if not isinstance(source, dict):
        raise CargaError("manifiesto: falta source")
    if (pbf, fecha, origen) != (source.get("sha256"), source.get("snapshotUtc"), source.get("snapshotOrigin")):
        raise CargaError("sidecar y manifiesto no coinciden en PBF, fecha u origen")
    graph = meta.get("graph")
    grafo = _sha256(graph.get("sha256") if isinstance(graph, dict) else None, "manifiesto: SHA-256 de grafo")
    bbox = _bbox(lugares.get("bbox"), "sidecar")
    area = meta.get("bbox")
    if not isinstance(area, dict):
        raise CargaError("manifiesto: bbox inválido")
    if bbox != _bbox([area.get(k) for k in ("west", "south", "east", "north")], "manifiesto"):
        raise CargaError("sidecar y manifiesto no coinciden en bbox")

    conteo = lugares.get("conteo")
    if (
        not isinstance(conteo, dict)
        or conteo.keys() != set(CLASES)
        or any(not _entero(n, 0, 2**63 - 1) for n in conteo.values())
    ):
        raise CargaError("sidecar: conteo inválido")
    features = lugares.get("features")
    if not isinstance(features, list):
        raise CargaError("sidecar: falta la lista features")
    filas = []
    observados = Counter()
    anterior = None
    for i, feature in enumerate(features):
        osm_id, clase, nombre, lon, lat = _fila(feature, i, bbox)
        if anterior is not None and anterior >= osm_id:
            raise CargaError(f"features[{i}]: osmId repetido o fuera de orden")
        anterior = osm_id
        observados[clase] += 1
        # Solo tokens validados: el texto OSM viaja en hexadecimal UTF-16LE, nunca como código SQL/sqlcmd.
        filas.append(f"    ({osm_id}, '{clase}', CONVERT(NVARCHAR(MAX), 0x{nombre}), {lon}, {lat})")
    if any(observados[clase] != conteo[clase] for clase in CLASES):
        raise CargaError("sidecar: conteo no coincide con features")

    w, s, e, n = bbox
    suburb, neighbourhood, quarter = (conteo[clase] for clase in CLASES)
    datos = [
        f"DECLARE @PbfEsperado VARCHAR(64) = '{pbf}', @GrafoEsperado CHAR(64) = '{grafo}';",
        f"DECLARE @FechaEsperada DATETIME2(0) = CONVERT(DATETIME2(0), '{fecha[:-1]}', 126);",
        f"DECLARE @Oeste INT = {w}, @Sur INT = {s}, @Este INT = {e}, @Norte INT = {n};",
        f"DECLARE @Suburb BIGINT = {suburb}, @Neighbourhood BIGINT = {neighbourhood}, @Quarter BIGINT = {quarter};",
    ]
    for lote in batched(filas, 1000):
        valores = ",\n".join(lote)
        datos.append(f"INSERT #BarriosCarga (OsmId, Place, Nombre, LonE7, LatE7) VALUES\n{valores};")
    try:
        plantilla = SQL.read_text(encoding="utf-8")
    except (OSError, UnicodeError) as exc:
        raise CargaError("no se pudo leer la plantilla sql/barrios_osm.sql del repositorio") from exc
    if plantilla.count(MARCADOR) != 1:
        raise CargaError("sql/barrios_osm.sql: se esperaba un marcador de datos")
    return plantilla.replace(MARCADOR, "\n".join(datos))


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("sidecar", type=Path, help="<grafo>.places.geojson")
    parser.add_argument("manifiesto", type=Path, help="Manifiesto JSON de la misma corrida de alerta-build")
    args = parser.parse_args()
    try:
        lote = preparar(args.sidecar, args.manifiesto)
    except CargaError as exc:
        print(f"barrios-osm: {exc}", file=sys.stderr)
        return 2
    sys.stdout.write(lote)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
