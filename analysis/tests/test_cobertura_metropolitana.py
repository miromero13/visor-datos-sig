"""S33: el área por defecto es el área metropolitana de Santa Cruz y el DEM cubre todo el rectángulo."""

import numpy as np
import pytest
import rasterio
from affine import Affine

from alerta_analysis import cli, config, susceptibilidad

METRO = (-63.5272, -18.2715, -62.7486, -17.0356)  # oeste, sur, este, norte (S33)
CENTRO = (-63.24, -17.86, -63.10, -17.72)  # cobertura anterior
TILE = "https://copernicus-dem-30m.s3.amazonaws.com/Copernicus_DSM_COG_10_{t}_DEM/Copernicus_DSM_COG_10_{t}_DEM.tif"


def test_default_bbox_is_the_metropolitan_area():
    assert config.SANTA_CRUZ_BBOX == METRO
    p = cli.build_parser()
    for argv in (["s2"], ["s1"], ["all"], ["poblacion"], ["susceptibilidad"]):
        assert p.parse_args(argv).bbox == METRO, argv


def test_dem_tiles_cover_the_bbox_and_its_margin():
    assert susceptibilidad.dem_urls(CENTRO) == [config.COPERNICUS_DEM["url"]]
    assert susceptibilidad.dem_urls(METRO) == [
        TILE.format(t=t) for t in ("S18_00_W064_00", "S18_00_W063_00", "S19_00_W064_00", "S19_00_W063_00")
    ]
    # Un borde norte exactamente en un grado entero no pide la tesela de más arriba.
    assert susceptibilidad.dem_urls((-63.5, -17.5, -63.2, -17.0)) == [TILE.format(t="S18_00_W064_00")]
    # El margen del TPI cruza el grado: entra la tesela vecina.
    assert susceptibilidad.dem_urls((-63.5, -17.5, -63.2, -17.0), margin_deg=0.01) == [
        TILE.format(t="S17_00_W064_00"),
        TILE.format(t="S18_00_W064_00"),
    ]


def test_cli_susceptibilidad_dem_defaults_to_the_tiles_of_the_bbox():
    args = cli.build_parser().parse_args(["susceptibilidad"])
    assert args.dem_url is None
    args = cli.build_parser().parse_args(["susceptibilidad", "--dem-url", "/a.tif", "--dem-url", "/b.tif"])
    assert args.dem_url == ["/a.tif", "/b.tif"]


def _tile(path, west, north, value, size=60):
    res = 1.0 / size / 10  # teselas de 0,1° con píxeles de 1/600°
    with rasterio.open(
        path, "w", driver="GTiff", width=size, height=size, count=1, dtype="float32", crs="EPSG:4326",
        transform=Affine(res, 0, west, 0, -res, north), nodata=-9999.0,
    ) as ds:  # fmt: skip
        ds.write(np.full((size, size), value, dtype=np.float32), 1)
    return str(path)


def test_dem_grid_mosaics_tiles_without_gaps(tmp_path):
    # Dos teselas contiguas de 0,1°: oeste con cota 400 m, este con 420 m; el área cruza la unión.
    west = _tile(tmp_path / "w.tif", -63.3, -17.7, 400.0)
    east = _tile(tmp_path / "e.tif", -63.2, -17.7, 420.0)
    bbox = (-63.23, -17.77, -63.17, -17.73)
    grid, dem, info = susceptibilidad.dem_grid([west, east], bbox, margin_m=100.0)
    assert np.isfinite(dem).all()
    assert dem.min() == pytest.approx(400.0) and dem.max() == pytest.approx(420.0)
    assert dem[:, 0].mean() == pytest.approx(400.0) and dem[:, -1].mean() == pytest.approx(420.0)
    assert [t["archivo"] for t in info["teselas"]] == [west, east]
    # Una sola ruta (texto) sigue funcionando y una tesela que no toca el área se omite.
    lejos = _tile(tmp_path / "x.tif", -60.0, -10.0, 1.0)
    _, solo, info1 = susceptibilidad.dem_grid(west, (-63.29, -17.77, -63.25, -17.73), margin_m=100.0)
    assert np.isfinite(solo).all() and solo.mean() == pytest.approx(400.0)
    _, _, info2 = susceptibilidad.dem_grid([west, lejos], (-63.29, -17.77, -63.25, -17.73), margin_m=100.0)
    assert [t["archivo"] for t in info2["teselas"]] == [west]
    assert info1["teselas"][0]["archivo"] == west
