"""Población por hexágono H3 (PT-30, D26, P3): WorldPop 100 m agregada a H3 resolución 9.

Método: cada píxel con población se divide en `k × k` subpíxeles con `población / k²` cada uno y cada
subpíxel se asigna a la celda H3 que contiene su centro. La suma se conserva exactamente; el submuestreo
reduce el error de asignar un píxel de ≈ 90 m entero a una sola celda de ≈ 174 m de lado. Se lee una
ventana con margen alrededor del área para que las celdas del borde queden completas, y se publican todas
las celdas cuyo centro cae en el área (también las de población 0, que la accesibilidad necesita).
"""

from __future__ import annotations

import csv
import gzip
import json
import platform
import shutil
import sqlite3
import time
from collections import defaultdict
from collections.abc import Sequence
from datetime import UTC, datetime
from pathlib import Path

import h3
import numpy as np
import rasterio
from rasterio.windows import Window, from_bounds

from . import __version__, fuentes
from .config import H3_RESOLUTION, KONTUR, WORLDPOP

CSV_COLUMNS = ("IdHex", "Resolucion", "Poblacion", "FuentePoblacion", "FechaFuente", "GeomWkt")
BBOX_MARGIN_DEG = 0.01  # ≈ 1,1 km: más que el diámetro de una celda de resolución 9 (≈ 0,35 km)


def cell_int(lat: float, lon: float, res: int = H3_RESOLUTION) -> int:
    """Índice H3 como entero de 64 bits (la API lo guarda como BIGINT; h3o devuelve el mismo valor)."""
    return h3.str_to_int(h3.latlng_to_cell(lat, lon, res))


def cells_in_bbox(bbox: Sequence[float], res: int = H3_RESOLUTION) -> set[int]:
    """Celdas cuyo centro cae dentro del rectángulo (oeste, sur, este, norte)."""
    w, s, e, n = bbox
    poly = h3.LatLngPoly([(s, w), (s, e), (n, e), (n, w)])
    return {h3.str_to_int(c) for c in h3.h3shape_to_cells(poly, res)}


def aggregate_raster(
    values: np.ndarray, transform, nodata: float | None, res: int = H3_RESOLUTION, k: int = 3
) -> dict[int, float]:
    """Suma de la población de cada píxel (ráster EPSG:4326) por celda H3, con `k × k` subpíxeles."""
    v = np.asarray(values, dtype=np.float64)
    valid = np.isfinite(v) & (v > 0)
    if nodata is not None:
        valid &= v != nodata
    rows, cols = np.nonzero(valid)
    out: dict[int, float] = defaultdict(float)
    if rows.size == 0:
        return dict(out)
    offs = (np.arange(k) + 0.5) / k
    share = v[rows, cols] / (k * k)
    for dr in offs:
        for dc in offs:
            xs, ys = rasterio.transform.xy(transform, rows + dr - 0.5, cols + dc - 0.5, offset="center")
            for lat, lon, p in zip(np.asarray(ys), np.asarray(xs), share, strict=True):
                out[h3.str_to_int(h3.latlng_to_cell(float(lat), float(lon), res))] += float(p)
    return dict(out)


def cell_wkt(cell: int) -> str:
    """Polígono WKT en orden lon lat (SQL Server `geometry::STGeomFromText(..., 4326)`)."""
    ring = [(lng, lat) for lat, lng in h3.cell_to_boundary(h3.int_to_str(cell))]
    ring.append(ring[0])
    return "POLYGON((" + ", ".join(f"{x:.7f} {y:.7f}" for x, y in ring) + "))"


def read_window(path: Path, bbox: Sequence[float], margin: float = BBOX_MARGIN_DEG):
    w, s, e, n = bbox
    with rasterio.open(path) as ds:
        win = from_bounds(w - margin, s - margin, e + margin, n + margin, ds.transform)
        win = win.round_offsets().round_lengths()
        win = win.intersection(Window(0, 0, ds.width, ds.height))
        data = ds.read(1, window=win)
        return data, ds.window_transform(win), ds.nodata, {"crs": str(ds.crs), "res": list(ds.res)}


def bbox_sum(values: np.ndarray, transform, nodata, bbox: Sequence[float]) -> float:
    """Suma de los píxeles cuyo centro cae dentro del rectángulo (control del total)."""
    w, s, e, n = bbox
    rows, cols = np.indices(values.shape)
    xs, ys = rasterio.transform.xy(transform, rows.ravel(), cols.ravel(), offset="center")
    xs, ys = np.asarray(xs).reshape(values.shape), np.asarray(ys).reshape(values.shape)
    v = np.asarray(values, dtype=np.float64)
    ok = np.isfinite(v) & (v > 0) & (xs >= w) & (xs <= e) & (ys >= s) & (ys <= n)
    if nodata is not None:
        ok &= v != nodata
    return float(v[ok].sum())


def kontur_table(gpkg: Path) -> tuple[str, str, str]:
    """(tabla, columna H3, columna de población) del GeoPackage de Kontur, leído con sqlite3."""
    con = sqlite3.connect(f"file:{gpkg}?mode=ro", uri=True)
    try:
        tables = [r[0] for r in con.execute("SELECT table_name FROM gpkg_contents WHERE data_type = 'features'")]
        for t in tables:
            cols = [r[1] for r in con.execute(f'PRAGMA table_info("{t}")')]
            if "h3" in cols and "population" in cols:
                return t, "h3", "population"
    finally:
        con.close()
    raise ValueError(f"{gpkg}: no se encontró una tabla con columnas h3 y population")


def kontur_compare(gpkg: Path, wp_cells: dict[int, float], target: set[int]) -> dict:
    """Compara WorldPop (res. 9 sumada a su padre de res. 8) con Kontur (res. 8) en las celdas de res. 8
    cuyas 7 hijas están todas en el área."""
    parents: dict[int, list[int]] = defaultdict(list)
    for c in target:
        parents[h3.str_to_int(h3.cell_to_parent(h3.int_to_str(c), 8))].append(c)
    full = {p: kids for p, kids in parents.items() if len(kids) == 7}
    table, hcol, pcol = kontur_table(gpkg)
    con = sqlite3.connect(f"file:{gpkg}?mode=ro", uri=True)
    kontur: dict[int, float] = {}
    try:
        for hx, pop in con.execute(f'SELECT "{hcol}", "{pcol}" FROM "{table}"'):
            cell = h3.str_to_int(hx) if isinstance(hx, str) else int(hx)
            if cell in full:
                kontur[cell] = float(pop)
    finally:
        con.close()
    ids = sorted(full)
    wp = np.array([sum(wp_cells.get(c, 0.0) for c in full[p]) for p in ids])
    ko = np.array([kontur.get(p, 0.0) for p in ids])
    r = float(np.corrcoef(wp, ko)[0, 1]) if len(ids) > 2 and wp.std() > 0 and ko.std() > 0 else None
    return {
        "tabla": table,
        "celdas_res8_completas": len(ids),
        "celdas_res8_con_dato_kontur": len(kontur),
        "poblacion_worldpop": round(float(wp.sum()), 1),
        "poblacion_kontur": round(float(ko.sum()), 1),
        "razon_worldpop_sobre_kontur": round(float(wp.sum() / ko.sum()), 4) if ko.sum() > 0 else None,
        "pearson_r_por_celda": round(r, 4) if r is not None else None,
    }


def write_csv(path: Path, rows: list[dict]) -> Path:
    """CSV UTF-8 con encabezado y campos de texto entre comillas: compatible con
    `BULK INSERT ... WITH (FORMAT = 'CSV', FIRSTROW = 2, CODEPAGE = '65001')` (SQL Server 2017+)."""
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", newline="", encoding="utf-8") as f:
        wr = csv.DictWriter(f, fieldnames=CSV_COLUMNS, quoting=csv.QUOTE_NONNUMERIC, lineterminator="\r\n")
        wr.writeheader()
        for r in rows:
            wr.writerow(r)
    return path


def write_geojson(path: Path, rows: list[dict], attribution: str) -> Path:
    """Vista previa. `IdHex` va como texto hexadecimal: el entero de 64 bits no cabe en un número de JS."""
    feats = []
    for r in rows:
        ring = [[lng, lat] for lat, lng in h3.cell_to_boundary(h3.int_to_str(r["IdHex"]))]
        ring.append(ring[0])
        feats.append(
            {
                "type": "Feature",
                "properties": {
                    "IdHex": h3.int_to_str(r["IdHex"]),
                    "Poblacion": r["Poblacion"],
                },
                "geometry": {"type": "Polygon", "coordinates": [[[round(x, 6), round(y, 6)] for x, y in ring]]},
            }
        )
    fc = {"type": "FeatureCollection", "attribution": attribution, "features": feats}
    path.write_text(json.dumps(fc, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    return path


def run_poblacion(
    out_dir: Path,
    bbox: Sequence[float],
    year: int,
    subpixel: int = 3,
    kontur: bool = True,
    cache_dir: Path | None = None,
    log=print,
) -> dict:
    t0 = time.monotonic()
    cache_dir = cache_dir or out_dir / "fuentes"
    url = WORLDPOP["url_template"].format(year=year)
    src = fuentes.download(url, cache_dir / f"worldpop-{year}", log=log)
    data, transform, nodata, rinfo = read_window(Path(src["archivo"]), bbox)
    log(f"WorldPop {year}: ventana {data.shape[1]}×{data.shape[0]} píxeles")
    sums = aggregate_raster(data, transform, nodata, H3_RESOLUTION, subpixel)
    target = cells_in_bbox(bbox, H3_RESOLUTION)
    fuente_txt = f"WorldPop R2025A v1 constrained 100 m, población estimada {year} (DOI {WORLDPOP['doi']})"
    rows = [
        {
            "IdHex": c,
            "Resolucion": H3_RESOLUTION,
            "Poblacion": round(sums.get(c, 0.0), 2),
            "FuentePoblacion": fuente_txt,
            "FechaFuente": WORLDPOP["release_date"],
            "GeomWkt": cell_wkt(c),
        }
        for c in sorted(target)
    ]
    pops = np.array([r["Poblacion"] for r in rows])
    stem = "hexagonos_poblacion"
    csv_path = write_csv(out_dir / f"{stem}.csv", rows)
    gj_path = write_geojson(out_dir / f"{stem}.geojson", rows, WORLDPOP["attribution"])
    comparison = None
    if kontur:
        try:
            ksrc = fuentes.download(KONTUR["url"], cache_dir / "kontur-bo-20261201", log=log)
            gz = Path(ksrc["archivo"])
            gpkg = gz.with_suffix("")
            if not gpkg.exists():
                with gzip.open(gz, "rb") as fi, open(gpkg, "wb") as fo:
                    shutil.copyfileobj(fi, fo)
            comparison = {"fuente": {**KONTUR, **ksrc}, **kontur_compare(gpkg, sums, target)}
        except Exception as e:  # el control cruzado es opcional: se informa y no frena la salida
            comparison = {"error": f"{type(e).__name__}: {e}"}
            log(f"Comparación con Kontur no disponible: {comparison['error']}")
    meta = {
        "capa": stem,
        "tabla_destino": "dbo.Hexagonos",
        "titulo": "Población por hexágono H3 resolución 9 (Santa Cruz de la Sierra, área metropolitana)",
        "area_bbox_wgs84": list(bbox),
        "h3": {
            "resolucion": H3_RESOLUTION,
            "biblioteca": f"h3-py {h3.__version__}",
            "criterio_celdas": "centro en el área",
        },
        "fuente": {**WORLDPOP, "anio_poblacion": year, **src, "raster": rinfo},
        "metodo": {
            "asignacion": f"cada píxel se divide en {subpixel}×{subpixel} subpíxeles con población/{subpixel**2}; "
            "cada subpíxel va a la celda que contiene su centro",
            "margen_lectura_grados": BBOX_MARGIN_DEG,
        },
        "resultado": {
            "celdas": len(rows),
            "celdas_con_poblacion": int((pops > 0).sum()),
            "poblacion_total_celdas": round(float(pops.sum()), 1),
            "poblacion_worldpop_en_rectangulo": round(bbox_sum(data, transform, nodata, bbox), 1),
            "poblacion_max_celda": round(float(pops.max()), 1) if len(pops) else None,
            "nota": "La suma de las celdas difiere de la del rectángulo porque las celdas del borde se cuentan "
            "completas (también la parte fuera del rectángulo) y las que tienen el centro afuera no se publican.",
        },
        "comparacion_kontur": comparison,
        "atribucion": WORLDPOP["attribution"],
        "archivos": [fuentes_info(csv_path), fuentes_info(gj_path)],
        "carga_sql": "analysis/sql/hexagonos.sql (BULK INSERT del CSV; ver README, «Carga en SQL Server»)",
        "software": {
            "alerta_analysis": __version__,
            "python": platform.python_version(),
            "h3": h3.__version__,
            "rasterio": rasterio.__version__,
            "gdal": rasterio.__gdal_version__,
            "numpy": np.__version__,
        },
        "generado_utc": datetime.now(UTC).replace(microsecond=0).isoformat(),
        "duracion_s": round(time.monotonic() - t0, 1),
    }
    (out_dir / f"{stem}.json").write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return meta


def fuentes_info(path: Path) -> dict:
    return {"archivo": path.name, "bytes": path.stat().st_size, "sha256": fuentes.sha256_file(path)}
