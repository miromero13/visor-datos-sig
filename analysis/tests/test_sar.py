import numpy as np
import pytest

from alerta_analysis import sar


def test_to_db_converts_linear_power_and_masks_non_positive():
    out = sar.to_db(np.array([1.0, 0.1, 0.01, 0.0, -1.0, np.nan], dtype=np.float32))
    assert out[:3] == pytest.approx([0.0, -10.0, -20.0])
    assert np.isnan(out[3:]).all()


def test_otsu_threshold_splits_bimodal_distribution():
    rng = np.random.default_rng(42)
    water = rng.normal(-22.0, 1.0, 4000)
    land = rng.normal(-8.0, 1.5, 6000)
    t = sar.otsu_threshold(np.concatenate([water, land, [np.nan]]))
    # Cualquier valor en el hueco entre ambas modas separa las clases.
    assert water.max() - 2.0 < t < land.min() + 2.0
    assert (water < t).mean() > 0.99
    assert (land >= t).mean() > 0.99


def test_otsu_threshold_rejects_empty_and_constant_input():
    with pytest.raises(ValueError):
        sar.otsu_threshold(np.array([np.nan, np.nan]))
    with pytest.raises(ValueError):
        sar.otsu_threshold(np.full(10, -12.0))


def test_choose_threshold_falls_back_when_otsu_is_implausible():
    land_only = np.random.default_rng(1).normal(-8.0, 2.0, 5000)
    choice = sar.choose_water_threshold(land_only, max_plausible_db=-15.0, fallback_db=-18.0)
    assert choice.method == "fijo (Otsu no plausible)"
    assert choice.threshold_db == -18.0
    assert choice.otsu_db is not None and choice.otsu_db > -15.0


def test_choose_threshold_keeps_plausible_otsu():
    rng = np.random.default_rng(7)
    values = np.concatenate([rng.normal(-23, 1, 3000), rng.normal(-9, 1, 3000)])
    choice = sar.choose_water_threshold(values, max_plausible_db=-15.0, fallback_db=-18.0)
    assert choice.method == "otsu"
    assert choice.threshold_db == choice.otsu_db


def test_box_mean_ignores_nan_and_keeps_shape():
    a = np.array([[1.0, 1.0, 1.0], [1.0, np.nan, 1.0], [1.0, 1.0, 4.0]], dtype=np.float32)
    out = sar.box_mean(a, 3)
    assert out.shape == a.shape
    assert np.isnan(out[1, 1])  # no inventa valor donde no había dato
    assert out[2, 1] == pytest.approx(8.0 / 5.0)
    assert out[0, 0] == pytest.approx(1.0)
    assert out[2, 2] == pytest.approx((1 + 1 + 4) / 3.0)


def test_box_mean_rejects_even_window():
    with pytest.raises(ValueError):
        sar.box_mean(np.zeros((3, 3)), 4)


def test_water_change_classes():
    pre = np.array([-25.0, -8.0, -8.0, -25.0, -8.0, np.nan], dtype=np.float32)
    post = np.array([-25.0, -24.0, -16.5, -8.0, -9.0, -20.0], dtype=np.float32)
    cls = sar.water_change_class(pre, post, threshold_db=-18.0, min_drop_db=3.0)
    assert cls.tolist() == [
        sar.CLASS_WATER_BOTH,
        sar.CLASS_NEW_WATER,
        sar.CLASS_NO_WATER,  # bajó 8.5 dB pero no cruzó el umbral
        sar.CLASS_WATER_GONE,
        sar.CLASS_NO_WATER,
        sar.NODATA_CLASS,
    ]


def test_new_water_requires_minimum_drop():
    pre = np.array([-17.0], dtype=np.float32)
    post = np.array([-19.0], dtype=np.float32)
    assert sar.water_change_class(pre, post, -18.0, 3.0)[0] == sar.CLASS_NO_WATER
    assert sar.water_change_class(pre, post, -18.0, 1.0)[0] == sar.CLASS_NEW_WATER
