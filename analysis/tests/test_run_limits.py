"""Límites de la corrida: escenas, tiempos HTTP, resolución y zoom justificado."""

import threading
import time

import pytest

from alerta_analysis import cli, config, outputs, pipeline
from alerta_analysis.stac import GDAL_HTTP_ENV, analysis_grid

SC_LAT = (config.SANTA_CRUZ_BBOX[1] + config.SANTA_CRUZ_BBOX[3]) / 2.0


def test_ground_resolution_at_santa_cruz_matches_documented_values():
    assert outputs.ground_resolution_m(12, SC_LAT) == pytest.approx(18.2, abs=0.05)
    assert outputs.ground_resolution_m(13, SC_LAT) == pytest.approx(9.1, abs=0.05)
    assert outputs.ground_resolution_m(10, SC_LAT) == pytest.approx(72.8, abs=0.1)


@pytest.mark.parametrize(("res", "zoom"), [(20.0, 12), (10.0, 13), (30.0, 12), (40.0, 11)])
def test_max_zoom_is_first_level_not_coarser_than_source(res, zoom):
    assert outputs.max_zoom_for_resolution(res, SC_LAT) == zoom


def test_defaults_bound_the_run():
    assert config.ANALYSIS_RESOLUTION_M == 20.0
    assert config.MAX_ZOOM == outputs.max_zoom_for_resolution(config.ANALYSIS_RESOLUTION_M, SC_LAT) == 12
    assert config.S2_MAX_SCENES == 6
    for key in ("GDAL_HTTP_TIMEOUT", "GDAL_HTTP_CONNECT_TIMEOUT", "GDAL_HTTP_MAX_RETRY", "GDAL_HTTP_LOW_SPEED_TIME"):
        assert int(GDAL_HTTP_ENV[key]) > 0


def test_analysis_grid_uses_requested_resolution():
    g20 = analysis_grid(config.SANTA_CRUZ_BBOX, res=20.0)
    g10 = analysis_grid(config.SANTA_CRUZ_BBOX, res=10.0)
    assert g20.transform.a == 20.0
    assert abs(g10.width - 2 * g20.width) <= 2  # alineación a múltiplos de cada resolución


def test_cli_derives_max_zoom_from_resolution_and_keeps_explicit_value():
    p = cli.build_parser()
    args = p.parse_args(["s2", "--resolution", "10"])
    assert args.max_zoom is None and args.resolution == 10.0 and args.max_scenes == 6
    args = p.parse_args(["s1", "--max-zoom", "14", "--scene-timeout", "30"])
    assert args.max_zoom == 14 and args.scene_timeout == 30.0


def test_load_scenes_keeps_order_and_reports_failures():
    def fn(x):
        if x == "b":
            raise OSError("HTTP 500")
        time.sleep(0.01 if x == "a" else 0)
        return x.upper()

    logs = []
    rep = pipeline.load_scenes(fn, ["a", "b", "c"], ["A1", "B1", "C1"], 3, 5, logs.append, "S2")
    assert rep.ok == ["A", "C"]
    assert rep.failed == [{"id": "B1", "motivo": "OSError: HTTP 500"}]
    assert any("3/3" in m for m in logs)
    assert any("descartada: B1" in m for m in logs)


def test_load_scenes_drops_hung_scene_after_timeout():
    release = threading.Event()

    def fn(x):
        if x == "hang":
            release.wait(10)
        return x

    t0 = time.monotonic()
    before = pipeline.ABANDONED["count"]
    rep = pipeline.load_scenes(fn, ["ok", "hang"], ["OK", "HANG"], 2, 0.3, lambda m: None)
    abandoned = pipeline.ABANDONED["count"] - before
    release.set()
    assert abandoned == 1  # la CLI sale sin esperar ese hilo
    assert time.monotonic() - t0 < 3
    assert rep.ok == ["ok"]
    assert rep.failed[0]["id"] == "HANG" and "sin respuesta" in rep.failed[0]["motivo"]


def test_zoom_justification_mentions_resolution_and_levels():
    text = pipeline.zoom_justification(20.0, SC_LAT, 10, 12)
    assert "z12 ≈ 18.2 m/píxel" in text and "20 m" in text and "z12" in text


def _write_utm_tif(path, data, left, top, res):
    import rasterio
    from affine import Affine

    with rasterio.open(
        path,
        "w",
        driver="GTiff",
        width=data.shape[1],
        height=data.shape[0],
        count=1,
        dtype=data.dtype,
        crs="EPSG:32720",
        transform=Affine(res, 0, left, 0, -res, top),
        nodata=0,
    ) as ds:
        ds.write(data, 1)


def test_grid_window_only_for_aligned_contained_grids():
    from affine import Affine

    from alerta_analysis.stac import Grid, grid_window

    src_t = Affine(10, 0, 400000, 0, -10, 8100000)
    g = Grid("EPSG:32720", Affine(20, 0, 400100, 0, -20, 8099900), 10, 5)
    win = grid_window(src_t, 1000, 1000, g)
    assert (win.col_off, win.row_off, win.width, win.height) == (10, 10, 20, 10)
    shifted = Grid("EPSG:32720", Affine(20, 0, 400105, 0, -20, 8099900), 10, 5)
    assert grid_window(src_t, 1000, 1000, shifted) is None  # borde no alineado
    assert grid_window(src_t, 25, 1000, g) is None  # se sale del raster
    finer = Grid("EPSG:32720", Affine(5, 0, 400100, 0, -5, 8099900), 10, 5)
    assert grid_window(src_t, 1000, 1000, finer) is None  # cuadrícula más fina que el origen


def test_read_into_grid_window_path_averages_10m_to_20m(tmp_path):
    import numpy as np
    from affine import Affine
    from rasterio.enums import Resampling

    from alerta_analysis.stac import GDAL_HTTP_ENV, Grid, read_into_grid

    data = np.arange(1, 1 + 40 * 40, dtype=np.uint16).reshape(40, 40)
    path = tmp_path / "b.tif"
    _write_utm_tif(path, data, 400000, 8100000, 10)
    g = Grid("EPSG:32720", Affine(20, 0, 400100, 0, -20, 8099900), 10, 5)
    out, nodata = read_into_grid(str(path), g, Resampling.average, GDAL_HTTP_ENV)
    expected = data[10:20, 10:30].reshape(5, 2, 10, 2).mean(axis=(1, 3))
    assert nodata == 0
    assert np.allclose(out, np.floor(expected), atol=1)  # uint16: GDAL redondea el promedio
    # Fuera del raster: cae en WarpedVRT y rellena con sin dato.
    outside = Grid("EPSG:32720", Affine(20, 0, 400300, 0, -20, 8099900), 10, 5)
    out2, _ = read_into_grid(str(path), outside, Resampling.average, GDAL_HTTP_ENV)
    assert out2.shape == (5, 10) and (out2[:, -1] == 0).all()


def test_select_s2_items_prefers_complete_tiles_then_low_cloud():
    from types import SimpleNamespace

    def item(i, cloud, nodata):
        props = {"eo:cloud_cover": cloud}
        if nodata is not None:
            props["s2:nodata_pixel_percentage"] = nodata
        return SimpleNamespace(id=i, properties=props)

    items = [item("parcial", 0.0, 60.0), item("b", 5.0, 0.0), item("a", 1.0, 2.0), item("sin_dato", 0.0, None)]
    assert [it.id for it in pipeline.select_s2_items(items, 3)] == ["a", "b", "parcial"]
    assert len(pipeline.select_s2_items(items, 6)) == 4


def test_planetary_computer_s2_source_maps_all_bands():
    src = config.S2_SOURCES["planetary-computer"]
    assert set(src.assets) == {"green", "red", "nir", "swir16", "scl"}
    assert src.signer == "planetary-computer" and not src.requires_account
