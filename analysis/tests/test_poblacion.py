"""Población por hexágono H3 (PT-30): índice igual al del motor (h3o), agregación y salida para SQL."""

import csv
import sqlite3

import h3
import numpy as np
import pytest
from affine import Affine

from alerta_analysis import config, poblacion

PLAZA = (-17.7834, -63.1821)


def test_plaza_cell_matches_engine_h3o_value():
    # Valor conocido de h3o (alerta-core / AlertaH3 en .NET, L19) para la Plaza 24 de Septiembre.
    assert poblacion.cell_int(*PLAZA, 9) == 0x898B221A42FFFFF
    assert h3.latlng_to_cell(*PLAZA, 9) == "898b221a42fffff"
    assert config.H3_RESOLUTION == 9


def test_cell_id_fits_signed_bigint():
    assert 0 < poblacion.cell_int(*PLAZA) < 2**63


def _grid(lat0=-17.78, lon0=-63.19, res=1 / 1200):
    return Affine(res, 0, lon0, 0, -res, lat0)


def test_aggregation_preserves_total_and_ignores_nodata():
    rng = np.random.default_rng(7)
    vals = rng.uniform(0, 40, size=(30, 30)).astype(np.float32)
    vals[0, :5] = -99999.0  # nodata de WorldPop
    vals[5, 5] = np.nan
    vals[6, 6] = 0.0
    sums = poblacion.aggregate_raster(vals, _grid(), -99999.0, 9, k=3)
    ok = np.isfinite(vals) & (vals > 0)
    assert sum(sums.values()) == pytest.approx(float(vals[ok].astype(np.float64).sum()), rel=1e-12)
    assert all(h3.get_resolution(h3.int_to_str(c)) == 9 for c in sums)


def test_single_pixel_goes_to_cell_of_its_center_when_k_is_1():
    t = _grid()
    vals = np.zeros((3, 3), dtype=np.float32)
    vals[1, 1] = 12.5
    sums = poblacion.aggregate_raster(vals, t, None, 9, k=1)
    lon, lat = t @ (1.5, 1.5)
    assert sums == {poblacion.cell_int(lat, lon, 9): pytest.approx(12.5)}


def test_subpixels_split_a_pixel_across_cells_without_losing_people():
    t = _grid(res=1 / 120)  # píxel de ≈ 0,9 km: siempre toca varias celdas de resolución 9
    vals = np.array([[90.0]], dtype=np.float32)
    sums = poblacion.aggregate_raster(vals, t, None, 9, k=3)
    assert len(sums) > 1 and sum(sums.values()) == pytest.approx(90.0)


def test_cells_in_bbox_use_center_containment():
    bbox = (-63.19, -17.79, -63.17, -17.77)
    cells = poblacion.cells_in_bbox(bbox, 9)
    assert poblacion.cell_int(-17.78, -63.18) in cells
    for c in cells:
        lat, lon = h3.cell_to_latlng(h3.int_to_str(c))
        assert bbox[1] <= lat <= bbox[3] and bbox[0] <= lon <= bbox[2]


def test_cell_wkt_is_closed_lon_lat_ring():
    wkt = poblacion.cell_wkt(poblacion.cell_int(*PLAZA))
    assert wkt.startswith("POLYGON((") and wkt.endswith("))")
    pts = wkt[len("POLYGON((") : -2].split(", ")
    assert len(pts) == 7 and pts[0] == pts[-1]
    x, y = (float(v) for v in pts[0].split())
    assert -63.2 < x < -63.17 and -17.8 < y < -17.77  # lon primero, lat después


def test_bbox_sum_counts_only_pixel_centers_inside():
    t = _grid(lat0=-17.0, lon0=-64.0, res=0.5)
    vals = np.array([[1.0, 2.0], [4.0, 8.0]])
    assert poblacion.bbox_sum(vals, t, None, (-64.0, -17.5, -63.5, -17.0)) == 1.0
    assert poblacion.bbox_sum(vals, t, None, (-64.0, -18.0, -63.0, -17.0)) == 15.0


def test_csv_is_bulk_insert_compatible(tmp_path):
    c = poblacion.cell_int(*PLAZA)
    row = {
        "IdHex": c,
        "Resolucion": 9,
        "Poblacion": 12.34,
        "FuentePoblacion": "WorldPop R2025A, año 2026",
        "FechaFuente": "2025-09-01",
        "GeomWkt": poblacion.cell_wkt(c),
    }
    path = poblacion.write_csv(tmp_path / "h.csv", [row])
    raw = path.read_bytes()
    assert raw.startswith(b'"IdHex","Resolucion"') and b"\r\n" in raw
    assert f"\r\n{c},9,12.34,".encode() in raw  # números sin comillas, BIGINT en decimal
    back = next(csv.DictReader(path.open(encoding="utf-8")))
    assert back["GeomWkt"] == row["GeomWkt"] and back["FuentePoblacion"] == row["FuentePoblacion"]


def test_geojson_ids_are_hex_strings(tmp_path):
    import json

    c = poblacion.cell_int(*PLAZA)
    path = poblacion.write_geojson(tmp_path / "h.geojson", [{"IdHex": c, "Poblacion": 3.0}], "WorldPop")
    feat = json.loads(path.read_text())["features"][0]
    assert feat["properties"]["IdHex"] == "898b221a42fffff"  # 64 bits no caben en un número de JavaScript
    ring = feat["geometry"]["coordinates"][0]
    assert ring[0] == ring[-1] and len(ring) == 7


def test_kontur_comparison_sums_children_of_complete_res8_cells(tmp_path):
    parent = h3.latlng_to_cell(*PLAZA, 8)
    kids = [h3.str_to_int(k) for k in h3.cell_to_children(parent, 9)]
    other = h3.str_to_int(h3.latlng_to_cell(-17.75, -63.15, 9))  # su padre no está completo: se excluye
    gpkg = tmp_path / "k.gpkg"
    con = sqlite3.connect(gpkg)
    con.execute("CREATE TABLE gpkg_contents (table_name TEXT, data_type TEXT)")
    con.execute("INSERT INTO gpkg_contents VALUES ('population', 'features')")
    con.execute("CREATE TABLE population (fid INTEGER, geom BLOB, h3 TEXT, population REAL)")
    con.execute("INSERT INTO population VALUES (1, NULL, ?, 100.0)", (parent,))
    con.commit()
    con.close()
    wp = dict.fromkeys(kids, 20.0) | {other: 999.0}
    res = poblacion.kontur_compare(gpkg, wp, set(kids) | {other})
    assert res["celdas_res8_completas"] == 1
    assert res["poblacion_worldpop"] == 140.0 and res["poblacion_kontur"] == 100.0
    assert res["razon_worldpop_sobre_kontur"] == 1.4


def test_cli_poblacion_defaults():
    from alerta_analysis import cli

    args = cli.build_parser().parse_args(["poblacion"])
    assert args.worldpop_year == config.WORLDPOP_DEFAULT_YEAR == 2026 and args.subpixel == 3
    assert "2026" in config.WORLDPOP["url_template"].format(year=2026)
