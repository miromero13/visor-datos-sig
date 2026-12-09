import json

import numpy as np
import pytest
import rasterio
from affine import Affine
from rasterio.enums import Resampling

from alerta_analysis import outputs
from alerta_analysis.stac import Grid, analysis_grid, scale_offset


def _grid(n=64):
    # 64×64 px de 10 m en UTM 20S, sobre Santa Cruz.
    return Grid("EPSG:32720", Affine(10.0, 0, 480000.0, 0, -10.0, 8030000.0), n, n)


def test_analysis_grid_is_aligned_to_20m_and_covers_bbox():
    g = analysis_grid((-63.24, -17.86, -63.10, -17.72))
    assert g.crs == "EPSG:32720"
    assert g.transform.a == 20.0 and g.transform.e == -20.0
    assert g.transform.c % 20 == 0 and g.transform.f % 20 == 0
    assert 700 < g.width < 800 and 750 < g.height < 825


def test_scale_offset_prefers_stac_raster_bands():
    asset = {"raster:bands": [{"scale": 0.0001, "offset": -0.1, "nodata": 0}]}
    assert scale_offset(asset, "05.12") == (0.0001, -0.1, 0)


def test_scale_offset_ignores_declared_offset_when_earth_search_already_applied_it():
    asset = {"raster:bands": [{"scale": 0.0001, "offset": -0.1, "nodata": 0}]}
    assert scale_offset(asset, "05.12", boa_offset_applied=True) == (0.0001, 0.0, 0)
    assert scale_offset({}, "05.12", boa_offset_applied=True) == (1e-4, 0.0, 0)
    assert scale_offset(asset, "05.12", boa_offset_applied=False) == (0.0001, -0.1, 0)


def test_scale_offset_falls_back_to_processing_baseline_rule():
    assert scale_offset({}, "05.12") == (1e-4, -0.1, 0)
    assert scale_offset({}, "03.01") == (1e-4, 0.0, 0)


def test_reproject_and_write_cog_in_web_mercator(tmp_path):
    g = _grid()
    data = np.linspace(-1, 1, 64 * 64, dtype=np.float32).reshape(64, 64)
    web, t = outputs.reproject_to_web(data, g, np.nan, Resampling.bilinear)
    path = outputs.write_cog(tmp_path / "x.tif", web, t, outputs.WEB_CRS, np.nan, ["ndbi"], {"layer": "x"})
    with rasterio.open(path) as ds:
        assert ds.crs.to_epsg() == 3857
        assert ds.descriptions == ("ndbi",)
        assert ds.tags()["layer"] == "x"
        assert ds.profile["blockxsize"] == 512 or ds.width < 512
        assert ds.tags(ns="IMAGE_STRUCTURE").get("LAYOUT") == "COG"
        arr = ds.read(1)
    assert np.nanmin(arr) >= -1.0 and np.nanmax(arr) <= 1.0


def test_render_classes_maps_palette_and_leaves_rest_transparent():
    cls = np.array([[0, 1], [2, 255]], dtype=np.uint8)
    rgba = outputs.render_classes(cls, {1: (1, 2, 3, 100), 2: (4, 5, 6, 200)})
    assert rgba[:, 0, 1].tolist() == [1, 2, 3, 100]
    assert rgba[:, 1, 0].tolist() == [4, 5, 6, 200]
    assert rgba[3, 0, 0] == 0 and rgba[3, 1, 1] == 0


def test_render_ramp_interpolates_and_hides_masked():
    v = np.array([[0.0, 0.15, 0.3, np.nan]], dtype=np.float32)
    show = np.array([[True, True, True, False]])
    rgba = outputs.render_ramp(v, show, 0.0, 0.3, (0, 0, 0), (200, 100, 0), 180)
    assert rgba[:3, 0, 0].tolist() == [0, 0, 0]
    assert rgba[:3, 0, 1].tolist() == [100, 50, 0]
    assert rgba[:3, 0, 2].tolist() == [200, 100, 0]
    assert rgba[3, 0].tolist() == [180, 180, 180, 0]


def test_write_pmtiles_produces_valid_archive_with_zoom_range(tmp_path):
    g = _grid(256)
    cls = np.zeros((256, 256), dtype=np.uint8)
    cls[64:192, 64:192] = 2
    rgba = outputs.render_classes(cls, {2: (0, 60, 255, 230)})
    web, t = outputs.reproject_to_web(rgba, g, 0, Resampling.nearest)
    tif = outputs.write_cog(tmp_path / "rgba.tif", web, t, outputs.WEB_CRS, None, ["r", "g", "b", "a"])
    pm = outputs.write_pmtiles(tif, tmp_path / "x.pmtiles", "x", "prueba", "Atribución de prueba", 12, 14, 512)
    from pmtiles.reader import MmapSource, Reader

    with open(pm, "rb") as f:
        reader = Reader(MmapSource(f))
        header = reader.header()
        meta = reader.metadata()
    assert (header["min_zoom"], header["max_zoom"]) == (12, 14)
    assert meta.get("attribution") == "Atribución de prueba"


def test_file_info_and_metadata_roundtrip(tmp_path):
    p = tmp_path / "a.bin"
    p.write_bytes(b"abc")
    info = outputs.file_info(p)
    assert info == {
        "archivo": "a.bin",
        "bytes": 3,
        "sha256": "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
    }
    m = outputs.write_metadata(tmp_path / "m.json", {"atribucion": "Contiene datos modificados de Copernicus"})
    assert json.loads(m.read_text(encoding="utf-8"))["atribucion"].startswith("Contiene")


@pytest.mark.parametrize("bad", ["1,2,3", "a,b,c,d"])
def test_cli_rejects_bad_bbox(bad, capsys):
    from alerta_analysis.cli import build_parser

    with pytest.raises(SystemExit):
        build_parser().parse_args(["s2", "--bbox", bad])


def test_cli_defaults_and_upload_instructions_never_delete():
    from datetime import date
    from pathlib import Path

    from alerta_analysis.cli import build_parser, upload_instructions

    a = build_parser(today=date(2026, 12, 9)).parse_args(["all"])
    assert (a.s2_start, a.s2_end) == (date(2026, 6, 1), date(2026, 9, 30))
    # max_zoom None = se deriva de --resolution (20 m -> z12, ver test_run_limits).
    assert (a.min_zoom, a.max_zoom, a.resolution) == (10, None, 20.0)
    # Sin evento por defecto (T36): ni modo automático ni fechas; la corrida técnica es opt-in.
    assert (a.tecnica, a.evento_fecha, a.evento_fuente, a.pre_date, a.post_date) == (False, None, None, None, None)
    text = upload_instructions(Path("/o"), ["alerta-s1-agua-nueva"])
    assert "upload-data.sh" in text and "/o/alerta-s1-agua-nueva.pmtiles" in text
    commands = [line for line in text.splitlines() if line.startswith("  ")]
    assert not any("--delete" in c for c in commands)
