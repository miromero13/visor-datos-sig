"""Variables de susceptibilidad por tramo: ventanas, muestreo sobre el tramo, distancia y validación."""

from pathlib import Path

import numpy as np
import pytest
import shapely
from affine import Affine

from alerta_analysis import cli, susceptibilidad
from alerta_analysis.stac import Grid


def test_box_mean_ignores_nan_and_matches_brute_force():
    rng = np.random.default_rng(3)
    a = rng.uniform(size=(9, 11))
    a[2, 3] = np.nan
    got = susceptibilidad.box_mean(a, 1)
    i, j = 3, 4
    win = a[i - 1 : i + 2, j - 1 : j + 2]
    assert got[i, j] == pytest.approx(np.nanmean(win))
    assert got[0, 0] == pytest.approx(np.nanmean(a[0:2, 0:2]))  # borde: solo celdas existentes
    assert np.isnan(susceptibilidad.box_mean(np.full((3, 3), np.nan), 1)).all()


def test_sample_and_mean_by_index():
    g = Grid("EPSG:32720", Affine(10, 0, 1000, 0, -10, 2000), 3, 2)
    arr = np.array([[1.0, 2.0, 3.0], [4.0, 5.0, np.nan]])
    xs = np.array([1005, 1025, 1015, 1025, 5000])
    ys = np.array([1995, 1995, 1985, 1985, 1995])
    vals = susceptibilidad.sample(g, arr, xs, ys)
    assert vals[:3].tolist() == [1.0, 3.0, 5.0] and np.isnan(vals[3]) and np.isnan(vals[4])
    means = susceptibilidad.mean_by_index(vals, np.array([0, 0, 1, 2, 2]), 3)
    assert means[0] == 2.0 and means[1] == 5.0 and np.isnan(means[2])


def test_nearest_distance_in_metres():
    lines = np.array([shapely.LineString([(0, 0), (100, 0)]), shapely.LineString([(0, 50), (100, 50)])])
    drains = np.array([shapely.LineString([(0, 80), (100, 80)])])
    assert susceptibilidad.nearest_distance(lines, drains).tolist() == [80.0, 30.0]
    assert np.isnan(susceptibilidad.nearest_distance(lines, np.array([]))).all()


def test_segment_samples_cover_the_line_every_step():
    lines = np.array([shapely.LineString([(0, 0), (35, 0)]), shapely.LineString([(0, 0), (0, 5)])])
    xs, ys, idx = susceptibilidad.segment_samples(lines, 10.0)
    assert (idx == 0).sum() == 5 and (idx == 1).sum() == 2  # 35 m -> 4 pasos de 8,75 m; extremos incluidos
    assert xs[idx == 0].max() == 35.0


def test_impervious_grid_reads_s2_classes_as_fraction(tmp_path):
    import rasterio

    from alerta_analysis.stac import analysis_grid

    bbox = (-63.19, -17.79, -63.18, -17.78)
    g = analysis_grid(bbox, res=20.0)
    cls = np.zeros((g.height, g.width), dtype=np.uint8)
    cls[:, : g.width // 2] = 1
    cls[0, :] = 255
    p = tmp_path / "c.tif"
    with rasterio.open(
        p, "w", driver="GTiff", width=g.width, height=g.height, count=1, dtype="uint8", crs=g.crs,
        transform=g.transform, nodata=255,
    ) as ds:  # fmt: skip
        ds.write(cls, 1)
    grid, built, _ = susceptibilidad.impervious_grid(p, bbox)
    assert grid.transform.a == 20.0
    assert np.isnan(built[0]).all()
    assert set(np.unique(built[1:][np.isfinite(built[1:])])) == {0.0, 1.0}
    assert np.nanmean(built[1:]) == pytest.approx(0.5, abs=0.05)


def test_validation_reports_class_of_nearest_segment_and_refuses_statistics_with_few_points():
    from alerta_analysis.susceptibilidad import lines_utm, validate

    seg = ((-177800000, -177800000), (-631800000, -631790000))  # tramo E-O de ≈ 106 m
    lines = lines_utm([seg])
    marks = [
        {"tipo": "nodo", "osm_id": 1, "lat": -17.78, "lon": -63.1795, "etiquetas": {"hazard": "flooding"}},
        {"tipo": "nodo", "osm_id": 2, "lat": -17.79, "lon": -63.1795, "etiquetas": {"hazard": "flooding"}},
    ]
    res = validate(marks, lines, np.array([7534139290001]), ["Alta"], np.array([0.7]), 100.0)
    assert res["puntos"][0]["tramo_mas_cercano"] == 7534139290001 and res["puntos"][0]["clase"] == "Alta"
    assert res["puntos"][1]["clase"] is None and res["puntos"][1]["distancia_m"] > 1000
    assert res["puntos_asociados"] == 1 and res["porcentaje_alta_o_muy_alta"] == 100.0
    assert "No hay validación estadística" in res["conclusion"]
    empty = validate([], lines, np.array([1]), ["Alta"], np.array([0.7]), 100.0)
    assert empty["porcentaje_alta_o_muy_alta"] is None


def test_cli_susceptibilidad_defaults_use_alerta_build_cache(monkeypatch, tmp_path):
    monkeypatch.setenv("ALERTA_OSM_CACHE", str(tmp_path))
    assert cli.osm_cache_dir() == tmp_path
    args = cli.build_parser().parse_args(["susceptibilidad"])
    assert args.graph == tmp_path / "santa-cruz.graph" and args.pbf == tmp_path / "bolivia-latest.osm.pbf"
    assert args.impervious_window_m == 50.0 and args.tpi_radius_m == 500.0
    assert args.dem_url is None  # S33: las teselas que cubren --bbox (test_cobertura_metropolitana)


def test_cli_susceptibilidad_fails_cleanly_without_graph(monkeypatch, tmp_path, capsys):
    monkeypatch.setenv("ALERTA_OSM_CACHE", str(tmp_path))
    assert cli.main(["susceptibilidad", "--out", str(tmp_path / "out")]) == 2
    assert "Falta el archivo de grafo" in capsys.readouterr().err
    assert not Path(tmp_path / "out").exists()
