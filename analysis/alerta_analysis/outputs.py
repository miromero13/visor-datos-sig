"""Salidas: COG en EPSG:3857, renderizado RGBA, PMTiles raster y metadatos JSON."""

from __future__ import annotations

import hashlib
import json
import shutil
import subprocess
import sys
from pathlib import Path

import numpy as np
import rasterio
from rasterio.enums import Resampling
from rasterio.io import MemoryFile
from rasterio.shutil import copy as rio_copy
from rasterio.warp import calculate_default_transform, reproject

from .stac import Grid

WEB_CRS = "EPSG:3857"
EARTH_CIRCUMFERENCE_M = 2 * np.pi * 6378137.0


def ground_resolution_m(zoom: int, lat_deg: float, tile_size: int = 512) -> float:
    """Metros en el terreno por píxel de tesela Web Mercator a esa latitud."""
    return EARTH_CIRCUMFERENCE_M * float(np.cos(np.radians(lat_deg))) / (tile_size * 2**zoom)


def max_zoom_for_resolution(res_m: float, lat_deg: float, tile_size: int = 512) -> int:
    """Primer zoom cuyo píxel en el terreno es <= res_m: más zoom no agrega detalle del origen."""
    for z in range(0, 25):
        if ground_resolution_m(z, lat_deg, tile_size) <= res_m:
            return z
    return 24


def reproject_to_web(
    bands: np.ndarray, grid: Grid, nodata: float, resampling: Resampling
) -> tuple[np.ndarray, rasterio.Affine]:
    """Reproyecta una pila (n, h, w) de la cuadrícula de análisis a EPSG:3857."""
    bands = np.asarray(bands)
    if bands.ndim == 2:
        bands = bands[None]
    n, h, w = bands.shape
    left, top = grid.transform.c, grid.transform.f
    right, bottom = left + grid.transform.a * w, top + grid.transform.e * h
    dst_t, dst_w, dst_h = calculate_default_transform(grid.crs, WEB_CRS, w, h, left, bottom, right, top)
    out = np.full((n, dst_h, dst_w), nodata, dtype=bands.dtype)
    for i in range(n):
        reproject(
            bands[i],
            out[i],
            src_transform=grid.transform,
            src_crs=grid.crs,
            src_nodata=nodata,
            dst_transform=dst_t,
            dst_crs=WEB_CRS,
            dst_nodata=nodata,
            resampling=resampling,
        )
    return out, dst_t


def write_cog(
    path: Path,
    bands: np.ndarray,
    transform,
    crs: str,
    nodata: float | None,
    descriptions: list[str],
    tags: dict[str, str] | None = None,
    overview_resampling: str = "nearest",
) -> Path:
    """Escribe un Cloud Optimized GeoTIFF (DEFLATE, teselas 512, overviews internas)."""
    bands = np.asarray(bands)
    if bands.ndim == 2:
        bands = bands[None]
    n, h, w = bands.shape
    profile = {
        "driver": "GTiff",
        "width": w,
        "height": h,
        "count": n,
        "dtype": bands.dtype.name,
        "crs": crs,
        "transform": transform,
        "nodata": nodata,
    }
    path.parent.mkdir(parents=True, exist_ok=True)
    with MemoryFile() as mem:
        with mem.open(**profile) as ds:
            ds.write(bands)
            for i, d in enumerate(descriptions, start=1):
                ds.set_band_description(i, d)
            if tags:
                ds.update_tags(**tags)
        with mem.open() as src:
            rio_copy(
                src,
                str(path),
                driver="COG",
                compress="DEFLATE",
                predictor="YES" if bands.dtype.kind == "f" else "NO",
                blocksize=512,
                overview_resampling=overview_resampling,
                num_threads="ALL_CPUS",
            )
    return path


def render_classes(cls: np.ndarray, palette: dict[int, tuple[int, int, int, int]]) -> np.ndarray:
    """Clases uint8 -> RGBA (4, h, w); las clases sin color quedan transparentes."""
    rgba = np.zeros((4, *cls.shape), dtype=np.uint8)
    for value, color in palette.items():
        sel = cls == value
        for b in range(4):
            rgba[b][sel] = color[b]
    return rgba


def render_ramp(
    values: np.ndarray,
    show: np.ndarray,
    vmin: float,
    vmax: float,
    low: tuple[int, int, int],
    high: tuple[int, int, int],
    alpha: int,
) -> np.ndarray:
    """Rampa lineal low->high sobre `values` donde `show` es verdadero; el resto, transparente."""
    t = np.clip((np.nan_to_num(values, nan=vmin) - vmin) / (vmax - vmin), 0.0, 1.0)
    rgba = np.zeros((4, *values.shape), dtype=np.uint8)
    for b in range(3):
        rgba[b] = np.round(low[b] + (high[b] - low[b]) * t).astype(np.uint8)
    rgba[3] = np.where(show, alpha, 0).astype(np.uint8)
    rgba[:3, ~show] = 0
    return rgba


def _rio_executable() -> str:
    candidate = Path(sys.executable).with_name("rio")
    if candidate.exists():
        return str(candidate)
    found = shutil.which("rio")
    if not found:
        raise RuntimeError("No se encontró el ejecutable 'rio' (instalá rasterio y rio-pmtiles en el venv).")
    return found


def write_pmtiles(
    rgba_tif: Path,
    out: Path,
    name: str,
    description: str,
    attribution: str,
    min_zoom: int,
    max_zoom: int,
    tile_size: int,
) -> Path:
    """PMTiles raster PNG con transparencia, generado con `rio pmtiles` (rio-pmtiles)."""
    if out.exists():
        out.unlink()
    cmd = [
        _rio_executable(),
        "pmtiles",
        str(rgba_tif),
        str(out),
        "--format",
        "PNG",
        "--rgba",
        "--zoom-levels",
        f"{min_zoom}..{max_zoom}",
        "--tile-size",
        str(tile_size),
        "--resampling",
        "nearest",
        "--name",
        name,
        "--description",
        description,
        "--attribution",
        attribution,
        "--silent",
        "-j",
        "4",
    ]
    subprocess.run(cmd, check=True)
    return out


def file_info(path: Path) -> dict:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return {"archivo": path.name, "bytes": path.stat().st_size, "sha256": h.hexdigest()}


def write_metadata(path: Path, meta: dict) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(meta, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return path


def lonlat_bounds(transform, width: int, height: int, crs: str) -> list[float]:
    from rasterio.warp import transform_bounds

    left, top = transform.c, transform.f
    right, bottom = left + transform.a * width, top + transform.e * height
    return [round(v, 6) for v in transform_bounds(crs, "EPSG:4326", left, bottom, right, top)]
