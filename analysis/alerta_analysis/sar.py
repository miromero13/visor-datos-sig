"""Sentinel-1: retrodispersión en dB, umbral de Otsu y detección de agua nueva."""

from __future__ import annotations

from dataclasses import dataclass

import numpy as np

NODATA_CLASS = 255
CLASS_NO_WATER = 0
CLASS_WATER_BOTH = 1  # agua antes y después (cuerpos de agua permanentes)
CLASS_NEW_WATER = 2  # agua solo después, con caída mínima de retrodispersión
CLASS_WATER_GONE = 3  # agua solo antes


def to_db(linear: np.ndarray) -> np.ndarray:
    """10·log10 de la potencia lineal; NaN para valores no positivos o faltantes."""
    lin = linear.astype(np.float32)
    out = np.full(lin.shape, np.nan, dtype=np.float32)
    ok = np.isfinite(lin) & (lin > 0)
    out[ok] = 10.0 * np.log10(lin[ok])
    return out


def otsu_threshold(values: np.ndarray, bins: int = 256) -> float:
    """Umbral de Otsu (1979) sobre el histograma de los valores finitos."""
    v = np.asarray(values, dtype=np.float64)
    v = v[np.isfinite(v)]
    if v.size == 0:
        raise ValueError("Otsu: no hay valores finitos")
    lo, hi = float(v.min()), float(v.max())
    if lo == hi:
        raise ValueError("Otsu: todos los valores son iguales")
    hist, edges = np.histogram(v, bins=bins, range=(lo, hi))
    centers = (edges[:-1] + edges[1:]) / 2.0
    w0 = np.cumsum(hist).astype(np.float64)
    w1 = w0[-1] - w0
    s0 = np.cumsum(hist * centers)
    m0 = np.divide(s0, w0, out=np.zeros_like(s0), where=w0 > 0)
    m1 = np.divide(s0[-1] - s0, w1, out=np.zeros_like(s0), where=w1 > 0)
    between = w0 * w1 * (m0 - m1) ** 2
    idx = int(np.argmax(between[:-1]))
    return float(edges[idx + 1])


@dataclass(frozen=True)
class ThresholdChoice:
    threshold_db: float
    method: str
    otsu_db: float | None


def choose_water_threshold(values_db: np.ndarray, max_plausible_db: float, fallback_db: float) -> ThresholdChoice:
    """Otsu si da un umbral plausible para agua (<= max_plausible_db); si no, umbral fijo."""
    try:
        t = otsu_threshold(values_db)
    except ValueError:
        return ThresholdChoice(fallback_db, "fijo (Otsu sin datos)", None)
    if t <= max_plausible_db:
        return ThresholdChoice(t, "otsu", t)
    return ThresholdChoice(fallback_db, "fijo (Otsu no plausible)", t)


def box_mean(a: np.ndarray, window: int) -> np.ndarray:
    """Media móvil cuadrada que ignora NaN (filtro de moteado tipo boxcar)."""
    if window < 1 or window % 2 == 0:
        raise ValueError("la ventana debe ser impar y positiva")
    a = np.asarray(a, dtype=np.float64)
    valid = np.isfinite(a)
    r = window // 2
    vals = np.pad(np.where(valid, a, 0.0), r)
    cnt = np.pad(valid.astype(np.float64), r)

    def window_sum(x: np.ndarray) -> np.ndarray:
        c = np.pad(x.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
        return c[window:, window:] - c[:-window, window:] - c[window:, :-window] + c[:-window, :-window]

    s = window_sum(vals)
    n = window_sum(cnt)
    out = np.divide(s, n, out=np.full(s.shape, np.nan), where=n > 0)
    out[~valid] = np.nan
    return out.astype(np.float32)


def water_change_class(pre_db: np.ndarray, post_db: np.ndarray, threshold_db: float, min_drop_db: float) -> np.ndarray:
    """Clases de cambio de agua entre una escena anterior y una posterior (VV en dB)."""
    valid = np.isfinite(pre_db) & np.isfinite(post_db)
    with np.errstate(invalid="ignore"):
        w_pre = pre_db < threshold_db
        w_post = post_db < threshold_db
        drop = (pre_db - post_db) >= min_drop_db
    out = np.full(pre_db.shape, CLASS_NO_WATER, dtype=np.uint8)
    out[w_pre & w_post] = CLASS_WATER_BOTH
    out[~w_pre & w_post & drop] = CLASS_NEW_WATER
    out[w_pre & ~w_post] = CLASS_WATER_GONE
    out[~valid] = NODATA_CLASS
    return out
