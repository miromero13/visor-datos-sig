"""AHP: pesos, razón de consistencia, normalización y clases por longitud (PT-33)."""

import numpy as np
import pytest

from alerta_analysis import ahp, susceptibilidad


def test_consistent_matrix_gives_exact_weights_and_zero_cr():
    # Matriz perfectamente consistente a_ij = w_i / w_j.
    w = np.array([0.6, 0.3, 0.1])
    res = ahp.ahp(w[:, None] / w[None, :])
    assert res.weights == pytest.approx(w)
    assert res.lambda_max == pytest.approx(3.0)
    assert res.cr == pytest.approx(0.0, abs=1e-9) and res.consistent


def test_cr_of_textbook_matrix():
    # n = 3: [[1,3,5],[1/3,1,3],[1/5,1/3,1]]: λmax ≈ 3,0385, CI ≈ 0,0193, CR ≈ 0,033 (RI = 0,58).
    m = np.array([[1, 3, 5], [1 / 3, 1, 3], [1 / 5, 1 / 3, 1]])
    res = ahp.ahp(m)
    assert res.lambda_max == pytest.approx(3.0385, abs=1e-3)
    assert res.ci == pytest.approx(0.0193, abs=1e-3)
    assert res.cr == pytest.approx(0.033, abs=1e-3)
    assert res.weights == pytest.approx([0.637, 0.258, 0.105], abs=2e-3)


def test_inconsistent_matrix_is_flagged():
    # a > b (9), b > c (9) pero c > a (9): circular.
    m = np.array([[1, 9, 1 / 9], [1 / 9, 1, 9], [9, 1 / 9, 1]])
    res = ahp.ahp(m)
    assert res.cr > ahp.CR_MAX and not res.consistent


def test_matrix_must_be_reciprocal_and_positive():
    with pytest.raises(ValueError, match="recíproca"):
        ahp.ahp(np.array([[1, 2], [2, 1]]))
    with pytest.raises(ValueError):
        ahp.ahp(np.array([[1, -2], [-0.5, 1]]))


def test_matrix_from_judgments_validates_scale_pairs_and_rationale():
    j = ahp.Judgment
    m = ahp.matrix_from_judgments(["a", "b"], [j("a", "b", 3, "porque sí, con fuente")])
    assert m[0, 1] == 3 and m[1, 0] == pytest.approx(1 / 3)
    with pytest.raises(ValueError, match="escala"):
        ahp.matrix_from_judgments(["a", "b"], [j("a", "b", 10, "x")])
    with pytest.raises(ValueError, match="justificación"):
        ahp.matrix_from_judgments(["a", "b"], [j("a", "b", 2, " ")])
    with pytest.raises(ValueError, match="faltan"):
        ahp.matrix_from_judgments(["a", "b", "c"], [j("a", "b", 2, "x")])
    with pytest.raises(ValueError, match="repetido"):
        ahp.matrix_from_judgments(["a", "b"], [j("a", "b", 2, "x"), j("b", "a", 2, "x")])


def test_model_v1_is_consistent_and_documented():
    res = susceptibilidad.model()
    assert res.cr < 0.1 and res.consistent
    w = dict(zip(res.criteria, res.weights, strict=True))
    assert sum(w.values()) == pytest.approx(1.0)
    # El plan pide peso bajo para GLO-30 (E9.3): la topografía es el criterio de menor peso.
    assert w["topografia"] == min(w.values()) and w["topografia"] < 0.15
    assert w["impermeabilidad"] > w["drenaje"] > w["topografia"]
    assert all(len(j.rationale) > 80 for j in susceptibilidad.JUDGMENTS)
    assert set(susceptibilidad.CRITERIA) == set(susceptibilidad.SENSE) == set(susceptibilidad.CRITERIA_TEXT)


def test_normalize_robust_minmax_with_direction():
    v = np.arange(101, dtype=float)  # percentiles 2 y 98 = 2 y 98
    up, info = ahp.normalize(v, True)
    down, _ = ahp.normalize(v, False)
    assert info["p_bajo"] == 2 and info["p_alto"] == 98
    assert up[0] == 0 and up[2] == 0 and up[50] == pytest.approx(0.5) and up[98] == 1 and up[100] == 1
    assert down == pytest.approx(1 - up)


def test_normalize_keeps_nan_and_handles_constant_values():
    s, _ = ahp.normalize(np.array([1.0, np.nan, 3.0]), True)
    assert np.isnan(s[1]) and s[0] == 0 and s[2] == 1
    s, _ = ahp.normalize(np.array([5.0, 5.0, 5.0]), True)
    assert (s == 0).all()  # sin variación el criterio no discrimina
    s, info = ahp.normalize(np.array([np.nan, np.nan]), True)
    assert np.isnan(s).all() and info["p_bajo"] is None


def test_weighted_index_rescales_weights_when_a_criterion_is_missing():
    scores = {"a": np.array([1.0, 1.0]), "b": np.array([0.0, np.nan])}
    idx, missing = ahp.weighted_index(scores, {"a": 0.75, "b": 0.25})
    assert idx[0] == pytest.approx(0.75)
    assert idx[1] == pytest.approx(1.0)  # solo "a" disponible: su peso pasa a 1
    assert list(missing) == [0, 1]


def test_classes_by_length_weighted_quintiles():
    values = np.array([0.1, 0.2, 0.3, 0.4, 0.5])
    lengths = np.array([100.0, 100.0, 100.0, 100.0, 100.0])
    breaks = ahp.weighted_quantile_breaks(values, lengths, (0.2, 0.4, 0.6, 0.8))
    assert breaks == pytest.approx([0.1, 0.2, 0.3, 0.4])
    assert ahp.classify(values, breaks) == list(ahp.CLASS_NAMES)
    # Un tramo muy largo arrastra los cortes: cada clase reúne ≈ 20 % de la longitud, no de los tramos.
    long_first = ahp.weighted_quantile_breaks(values, np.array([400.0, 25, 25, 25, 25]), (0.2, 0.4, 0.6, 0.8))
    assert long_first == pytest.approx([0.1, 0.1, 0.1, 0.1])
    assert ahp.classify(np.array([np.nan]), breaks) == [None]
