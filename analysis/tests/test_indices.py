import numpy as np
import pytest

from alerta_analysis import indices


def test_normalized_difference_matches_formula_and_handles_zero_sum():
    a = np.array([0.5, 0.2, 0.0, np.nan], dtype=np.float32)
    b = np.array([0.1, 0.2, 0.0, 0.3], dtype=np.float32)
    out = indices.normalized_difference(a, b)
    assert out[0] == pytest.approx((0.5 - 0.1) / (0.5 + 0.1))
    assert out[1] == pytest.approx(0.0)
    assert np.isnan(out[2])  # 0/0 -> sin dato, no división por cero
    assert np.isnan(out[3])


def test_ndvi_ndbi_mndwi_use_the_documented_bands():
    green, red, nir, swir = (np.array([v], dtype=np.float32) for v in (0.08, 0.06, 0.40, 0.20))
    assert indices.ndvi(nir, red)[0] == pytest.approx((0.40 - 0.06) / 0.46)
    assert indices.ndbi(swir, nir)[0] == pytest.approx((0.20 - 0.40) / 0.60)
    assert indices.mndwi(green, swir)[0] == pytest.approx((0.08 - 0.20) / 0.28)


def test_scl_valid_mask_rejects_clouds_shadows_and_nodata():
    scl = np.array([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11], dtype=np.uint8)
    valid = indices.scl_valid_mask(scl)
    assert valid.tolist() == [False, False, True, False, True, True, True, True, False, False, False, True]


def test_scl_valid_mask_accepts_custom_invalid_classes():
    scl = np.array([4, 6], dtype=np.uint8)
    assert indices.scl_valid_mask(scl, invalid_classes=(6,)).tolist() == [True, False]


def test_median_composite_ignores_masked_observations():
    stack = np.array([[1.0, 5.0], [3.0, np.nan], [100.0, 7.0]], dtype=np.float32)
    valid = np.array([[True, True], [True, True], [False, True]])
    comp, count = indices.median_composite(stack, valid)
    assert comp.tolist() == [2.0, 6.0]
    assert count.tolist() == [2, 2]


def test_median_composite_without_observations_is_nan():
    stack = np.ones((2, 1), dtype=np.float32)
    comp, count = indices.median_composite(stack, np.zeros((2, 1), dtype=bool))
    assert np.isnan(comp[0]) and count[0] == 0


def test_built_up_mask_requires_ndbi_low_ndvi_and_no_water():
    ndbi = np.array([0.10, 0.10, 0.10, -0.20, np.nan], dtype=np.float32)
    ndvi = np.array([0.10, 0.60, 0.10, 0.10, 0.10], dtype=np.float32)
    mndwi = np.array([-0.30, -0.30, 0.40, -0.30, -0.30], dtype=np.float32)
    cls = indices.built_up_class(ndbi, ndvi, mndwi, ndbi_min=0.0, ndvi_max=0.25, mndwi_max=0.0)
    assert cls.tolist() == [1, 0, 0, 0, indices.NODATA_CLASS]


def test_apply_scale_offset_converts_dn_to_reflectance_and_nodata_to_nan():
    dn = np.array([0, 1000, 3000], dtype=np.uint16)
    out = indices.apply_scale_offset(dn, scale=0.0001, offset=-0.1, nodata=0)
    assert np.isnan(out[0])
    assert out[1] == pytest.approx(0.0, abs=1e-6)
    assert out[2] == pytest.approx(0.2, abs=1e-6)
