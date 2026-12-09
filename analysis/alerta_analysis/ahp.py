"""AHP (Saaty), normalización de criterios y clases por cuantiles ponderados por longitud."""

from __future__ import annotations

from collections.abc import Sequence
from dataclasses import dataclass

import numpy as np

# Índice aleatorio (RI) de Saaty para n = 1..10 (Saaty, 1980, The Analytic Hierarchy Process).
RANDOM_INDEX = {1: 0.0, 2: 0.0, 3: 0.58, 4: 0.90, 5: 1.12, 6: 1.24, 7: 1.32, 8: 1.41, 9: 1.45, 10: 1.49}
CR_MAX = 0.10  # umbral de consistencia aceptable de Saaty
SAATY_SCALE = (1, 2, 3, 4, 5, 6, 7, 8, 9)


@dataclass(frozen=True)
class Judgment:
    """`a` es `value` veces más importante que `b` (escala de Saaty 1–9), con su justificación."""

    a: str
    b: str
    value: float
    rationale: str


@dataclass(frozen=True)
class AhpResult:
    criteria: tuple[str, ...]
    matrix: np.ndarray
    weights: np.ndarray
    lambda_max: float
    ci: float
    cr: float

    @property
    def consistent(self) -> bool:
        return self.cr < CR_MAX

    def as_dict(self) -> dict:
        return {
            "criterios": list(self.criteria),
            "matriz": [[round(float(v), 6) for v in row] for row in self.matrix],
            "pesos": {c: round(float(w), 6) for c, w in zip(self.criteria, self.weights, strict=True)},
            "lambda_max": round(self.lambda_max, 6),
            "indice_consistencia_ci": round(self.ci, 6),
            "indice_aleatorio_ri": RANDOM_INDEX[len(self.criteria)],
            "razon_consistencia_cr": round(self.cr, 6),
            "consistente": self.consistent,
        }


def matrix_from_judgments(criteria: Sequence[str], judgments: Sequence[Judgment]) -> np.ndarray:
    """Matriz recíproca completa a partir de un juicio por par (exactamente uno por par)."""
    idx = {c: i for i, c in enumerate(criteria)}
    n = len(criteria)
    m = np.ones((n, n), dtype=float)
    seen: set[frozenset[str]] = set()
    for j in judgments:
        if j.a not in idx or j.b not in idx or j.a == j.b:
            raise ValueError(f"juicio con criterios inválidos: {j.a!r} / {j.b!r}")
        pair = frozenset((j.a, j.b))
        if pair in seen:
            raise ValueError(f"par repetido: {j.a} / {j.b}")
        seen.add(pair)
        if not any(np.isclose(j.value, v) or np.isclose(j.value, 1.0 / v) for v in SAATY_SCALE):
            raise ValueError(f"valor fuera de la escala de Saaty: {j.value}")
        if not j.rationale.strip():
            raise ValueError(f"juicio sin justificación: {j.a} / {j.b}")
        m[idx[j.a], idx[j.b]] = j.value
        m[idx[j.b], idx[j.a]] = 1.0 / j.value
    if len(seen) != n * (n - 1) // 2:
        raise ValueError(f"faltan juicios: {len(seen)} de {n * (n - 1) // 2} pares")
    return m


def ahp(matrix: np.ndarray, criteria: Sequence[str] | None = None) -> AhpResult:
    """Pesos por el autovector principal; CI = (λmax − n)/(n − 1); CR = CI/RI."""
    m = np.asarray(matrix, dtype=float)
    n = m.shape[0]
    if m.shape != (n, n) or n < 1 or n > max(RANDOM_INDEX):
        raise ValueError("la matriz debe ser cuadrada, de 1 a 10 criterios")
    if np.any(m <= 0) or not np.allclose(m * m.T, 1.0):
        raise ValueError("la matriz debe ser positiva y recíproca (a_ij · a_ji = 1)")
    vals, vecs = np.linalg.eig(m)
    k = int(np.argmax(vals.real))
    w = np.abs(vecs[:, k].real)
    w = w / w.sum()
    lam = float(vals[k].real)
    ci = (lam - n) / (n - 1) if n > 2 else 0.0
    ri = RANDOM_INDEX[n]
    cr = ci / ri if ri > 0 else 0.0
    names = tuple(criteria) if criteria is not None else tuple(f"c{i + 1}" for i in range(n))
    return AhpResult(names, m, w, lam, max(ci, 0.0), max(cr, 0.0))


def normalize(
    values: np.ndarray, higher_is_more_susceptible: bool, lo_pct: float = 2.0, hi_pct: float = 98.0
) -> tuple[np.ndarray, dict]:
    """Puntaje 0–1 por mín–máx robusto: recorta a los percentiles `lo_pct`/`hi_pct` y escala lineal.

    `NaN` (sin dato) queda `NaN`. Sin variación entre los percentiles el criterio no discrimina y todos
    los puntajes valen 0. Devuelve también los límites usados, para el sidecar de metadatos.
    """
    v = np.asarray(values, dtype=float)
    ok = np.isfinite(v)
    out = np.full(v.shape, np.nan)
    if not ok.any():
        return out, {"p_bajo": None, "p_alto": None, "percentiles": [lo_pct, hi_pct]}
    lo, hi = (float(x) for x in np.percentile(v[ok], [lo_pct, hi_pct]))
    if hi - lo <= 0:
        out[ok] = 0.0
    else:
        s = (np.clip(v[ok], lo, hi) - lo) / (hi - lo)
        out[ok] = s if higher_is_more_susceptible else 1.0 - s
    info = {
        "p_bajo": round(lo, 6),
        "p_alto": round(hi, 6),
        "percentiles": [lo_pct, hi_pct],
        "sentido": "mayor valor = más susceptible" if higher_is_more_susceptible else "menor valor = más susceptible",
    }
    return out, info


def weighted_index(scores: dict[str, np.ndarray], weights: dict[str, float]) -> tuple[np.ndarray, np.ndarray]:
    """Suma ponderada. Si a un tramo le falta un criterio (`NaN`), los pesos de los demás se reescalan
    para sumar 1 en ese tramo; devuelve también cuántos criterios faltaron por tramo."""
    names = list(weights)
    s = np.vstack([np.asarray(scores[c], dtype=float) for c in names])
    w = np.array([weights[c] for c in names], dtype=float)[:, None]
    ok = np.isfinite(s)
    wsum = (w * ok).sum(axis=0)
    num = (w * np.where(ok, s, 0.0)).sum(axis=0)
    idx = np.where(wsum > 0, num / np.where(wsum > 0, wsum, 1.0), np.nan)
    return idx, (~ok).sum(axis=0)


CLASS_NAMES = ("Muy baja", "Baja", "Media", "Alta", "Muy alta")


def weighted_quantile_breaks(values: np.ndarray, weights: np.ndarray, probs: Sequence[float]) -> list[float]:
    """Cortes tales que cada clase reúne la fracción indicada del peso total (aquí, de la longitud)."""
    v = np.asarray(values, dtype=float)
    w = np.asarray(weights, dtype=float)
    ok = np.isfinite(v) & (w > 0)
    order = np.argsort(v[ok], kind="stable")
    vs, ws = v[ok][order], w[ok][order]
    cum = np.cumsum(ws) / ws.sum()
    return [float(vs[min(int(np.searchsorted(cum, p, side="left")), len(vs) - 1)]) for p in probs]


def classify(values: np.ndarray, breaks: Sequence[float], names: Sequence[str] = CLASS_NAMES) -> list[str | None]:
    """Clase i si `breaks[i-1] < valor <= breaks[i]`; `None` para `NaN`."""
    if len(names) != len(breaks) + 1:
        raise ValueError("debe haber una clase más que cortes")
    v = np.asarray(values, dtype=float)
    pos = np.searchsorted(np.asarray(breaks, dtype=float), v, side="left")
    return [names[int(p)] if np.isfinite(x) else None for p, x in zip(pos, v, strict=True)]
