"""Índices espectrales Sentinel-2, máscara de nubes SCL y compuesto de mediana."""

from __future__ import annotations

import warnings

import numpy as np

NODATA_CLASS = 255
CLASS_NOT_BUILT = 0
CLASS_BUILT = 1

# Clases SCL de Sen2Cor que se descartan: 0 sin dato, 1 saturado o defectuoso,
# 3 sombra de nube, 8 nube de probabilidad media, 9 nube de probabilidad alta, 10 cirro.
DEFAULT_SCL_INVALID = (0, 1, 3, 8, 9, 10)


def apply_scale_offset(dn: np.ndarray, scale: float, offset: float, nodata: float | None) -> np.ndarray:
    """Convierte números digitales a reflectancia: dn * scale + offset; nodata -> NaN."""
    out = dn.astype(np.float32) * np.float32(scale) + np.float32(offset)
    if nodata is not None:
        out[dn == nodata] = np.nan
    return out


def normalized_difference(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    """(a - b) / (a + b); NaN donde a + b == 0 o falta un dato."""
    a = a.astype(np.float32)
    b = b.astype(np.float32)
    den = a + b
    with np.errstate(divide="ignore", invalid="ignore"):
        out = (a - b) / den
    out[~np.isfinite(out)] = np.nan
    return out


def ndvi(nir: np.ndarray, red: np.ndarray) -> np.ndarray:
    """NDVI = (B08 - B04) / (B08 + B04)."""
    return normalized_difference(nir, red)


def ndbi(swir16: np.ndarray, nir: np.ndarray) -> np.ndarray:
    """NDBI = (B11 - B08) / (B11 + B08) (Zha et al., 2003)."""
    return normalized_difference(swir16, nir)


def mndwi(green: np.ndarray, swir16: np.ndarray) -> np.ndarray:
    """MNDWI = (B03 - B11) / (B03 + B11) (Xu, 2006)."""
    return normalized_difference(green, swir16)


def scl_valid_mask(scl: np.ndarray, invalid_classes=DEFAULT_SCL_INVALID) -> np.ndarray:
    """True donde la clase SCL no es nube, sombra, cirro, saturado ni sin dato."""
    return ~np.isin(scl, np.asarray(invalid_classes))


def median_composite(stack: np.ndarray, valid: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """Mediana por píxel de las observaciones válidas y finitas de una pila (n, ...)."""
    data = np.where(valid & np.isfinite(stack), stack, np.nan).astype(np.float32)
    count = np.isfinite(data).sum(axis=0).astype(np.uint16)
    with warnings.catch_warnings():
        warnings.simplefilter("ignore", RuntimeWarning)  # "All-NaN slice" donde no hay observaciones
        comp = np.nanmedian(data, axis=0).astype(np.float32)
    return comp, count


def built_up_class(
    ndbi_v: np.ndarray,
    ndvi_v: np.ndarray,
    mndwi_v: np.ndarray,
    ndbi_min: float,
    ndvi_max: float,
    mndwi_max: float,
) -> np.ndarray:
    """1 construido/impermeable: NDBI > ndbi_min, NDVI < ndvi_max y MNDWI < mndwi_max; 255 sin dato."""
    valid = np.isfinite(ndbi_v) & np.isfinite(ndvi_v) & np.isfinite(mndwi_v)
    with np.errstate(invalid="ignore"):
        built = (ndbi_v > ndbi_min) & (ndvi_v < ndvi_max) & (mndwi_v < mndwi_max)
    out = np.where(built, CLASS_BUILT, CLASS_NOT_BUILT).astype(np.uint8)
    out[~valid] = NODATA_CLASS
    return out
