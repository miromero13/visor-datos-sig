"""Búsqueda STAC, firma de URLs y lectura de activos en la cuadrícula de análisis."""

from __future__ import annotations

import os
from dataclasses import dataclass

import numpy as np
import rasterio
from affine import Affine
from rasterio.crs import CRS
from rasterio.enums import Resampling
from rasterio.vrt import WarpedVRT
from rasterio.warp import transform_bounds
from rasterio.windows import Window

from .config import ANALYSIS_CRS, ANALYSIS_RESOLUTION_M, STAC_TIMEOUT_S, Source

GDAL_HTTP_ENV = {
    "GDAL_DISABLE_READDIR_ON_OPEN": "EMPTY_DIR",
    "CPL_VSIL_CURL_ALLOWED_EXTENSIONS": ".tif,.tiff,.jp2",
    "GDAL_HTTP_MULTIRANGE": "YES",
    "GDAL_HTTP_MERGE_CONSECUTIVE_RANGES": "YES",
    "GDAL_HTTP_MAX_RETRY": "4",
    "GDAL_HTTP_RETRY_DELAY": "2",
    # Sin estos límites, una conexión que deja de responder bloquea la lectura indefinidamente.
    "GDAL_HTTP_CONNECT_TIMEOUT": "20",
    "GDAL_HTTP_TIMEOUT": "90",
    "GDAL_HTTP_LOW_SPEED_TIME": "60",
    "GDAL_HTTP_LOW_SPEED_LIMIT": "1024",
    "VSI_CACHE": "TRUE",
}


@dataclass(frozen=True)
class Grid:
    crs: str
    transform: Affine
    width: int
    height: int


def analysis_grid(bbox_wgs84, crs: str = ANALYSIS_CRS, res: float = ANALYSIS_RESOLUTION_M) -> Grid:
    """Cuadrícula alineada a múltiplos de `res` que cubre la caja WGS84."""
    left, bottom, right, top = transform_bounds("EPSG:4326", crs, *bbox_wgs84, densify_pts=21)
    left = np.floor(left / res) * res
    bottom = np.floor(bottom / res) * res
    right = np.ceil(right / res) * res
    top = np.ceil(top / res) * res
    width = int(round((right - left) / res))
    height = int(round((top - bottom) / res))
    return Grid(crs, Affine(res, 0.0, float(left), 0.0, -res, float(top)), width, height)


def scale_offset(
    asset_dict: dict, processing_baseline: str | None, boa_offset_applied: bool = False
) -> tuple[float, float, float | None]:
    """Escala, desplazamiento y nodata de una banda L2A.

    Usa `raster:bands` del STAC si existe. Si no, aplica la regla de ESA: desde la línea base de
    procesamiento 04.00 (enero de 2022) la reflectancia es (DN - 1000) / 10000.

    `boa_offset_applied` (propiedad `earthsearch:boa_offset_applied` de Earth Search): los DN ya traen
    restado el BOA_ADD_OFFSET y el desplazamiento es 0 aunque `raster:bands` declare −0,1. Medido el
    2026-12-09 sobre S2B 20KMF 2026-06-20: Earth Search con −0,1 daba NIR 0,0997 (mediana) por debajo del
    mismo producto de Planetary Computer con la regla de ESA, es decir, el desplazamiento aplicado dos veces.
    """
    bands = asset_dict.get("raster:bands") or [{}]
    b = bands[0]
    if "scale" in b:
        offset = 0.0 if boa_offset_applied else float(b.get("offset", 0.0))
        return float(b["scale"]), offset, b.get("nodata", 0)
    if boa_offset_applied:
        return 1e-4, 0.0, b.get("nodata", 0)
    offset = 0.0
    if processing_baseline:
        try:
            if float(processing_baseline) >= 4.0:
                offset = -0.1
        except ValueError:
            pass
    return 1e-4, offset, b.get("nodata", 0)


def open_client(source: Source):
    from pystac_client import Client

    modifier = None
    if source.signer == "planetary-computer":
        import planetary_computer

        modifier = planetary_computer.sign_inplace
    return Client.open(source.stac_url, modifier=modifier, timeout=STAC_TIMEOUT_S)


def gdal_env(source: Source) -> dict[str, str]:
    env = dict(GDAL_HTTP_ENV)
    env.update(source.gdal_env)
    if source.requires_account and source.id == "cdse":
        missing = [k for k in ("AWS_ACCESS_KEY_ID", "AWS_SECRET_ACCESS_KEY") if not os.environ.get(k)]
        if missing:
            raise RuntimeError(
                f"La fuente {source.id} requiere credenciales S3 de Copernicus Data Space: faltan "
                f"{', '.join(missing)} (cuenta pendiente, T3/PT-40)."
            )
    return env


def grid_window(src_transform, src_width: int, src_height: int, grid: Grid):
    """Ventana del raster de origen que coincide exactamente con la cuadrícula, o None.

    Solo si el origen está en el mismo CRS, sin rotación, con píxeles que dividen a los de la
    cuadrícula, bordes alineados y la cuadrícula completa dentro del raster. En ese caso se lee con
    `out_shape` y GDAL usa las overviews internas del COG en vez de la resolución completa.
    """
    a, e = src_transform.a, src_transform.e
    if src_transform.b or src_transform.d or a <= 0 or e >= 0:
        return None
    ratio = grid.transform.a / a
    if abs(ratio - round(ratio)) > 1e-6 or round(ratio) < 1 or abs(e + a) > 1e-9:
        return None
    col = (grid.transform.c - src_transform.c) / a
    row = (grid.transform.f - src_transform.f) / e
    if abs(col - round(col)) > 1e-6 or abs(row - round(row)) > 1e-6:
        return None
    col, row, r = int(round(col)), int(round(row)), int(round(ratio))
    w, h = grid.width * r, grid.height * r
    if col < 0 or row < 0 or col + w > src_width or row + h > src_height:
        return None
    return Window(col, row, w, h)


def read_into_grid(href: str, grid: Grid, resampling: Resampling, env: dict[str, str]):
    """Lee la banda 1 de un raster remoto en la cuadrícula. Devuelve (arreglo, nodata).

    Mismo CRS y alineado (Sentinel-2 en UTM 20S): lectura por ventana con overviews. Si no
    (Sentinel-1 RTC u otro CRS): reproyección con WarpedVRT, que también lee solo los bloques del área.
    """
    with rasterio.Env(**env), rasterio.open(href) as src:
        nodata = src.nodata
        same_crs = src.crs is not None and src.crs == CRS.from_user_input(grid.crs)
        win = grid_window(src.transform, src.width, src.height, grid) if same_crs else None
        if win is not None:
            return src.read(1, window=win, out_shape=(grid.height, grid.width), resampling=resampling), nodata
        with WarpedVRT(
            src,
            crs=grid.crs,
            transform=grid.transform,
            width=grid.width,
            height=grid.height,
            resampling=resampling,
            src_nodata=nodata,
            nodata=nodata,
        ) as vrt:
            return vrt.read(1), nodata
