import numpy as np
import pandas as pd
import pytest

from src.features.build_features import FEATURE_COLUMNS, build_features
from src.models.metrics import mae, mape, rmse


@pytest.fixture
def hourly():
    """15 days of synthetic hourly data: consumption = running hour number."""
    ts_utc = pd.date_range("2025-03-20", periods=15 * 24, freq="h", tz="UTC")
    return pd.DataFrame({
        "ts_utc": ts_utc,
        "ts_tr": ts_utc.tz_convert("Europe/Istanbul").tz_localize(None),
        "consumption_mwh": np.arange(len(ts_utc), dtype=float) + 1000,
        "temp_weighted_c": 20.0,
    })


@pytest.fixture
def holidays():
    return pd.DataFrame({
        "holiday_date": ["2025-03-29", "2025-03-30", "2025-03-31", "2025-04-01"],
        "holiday_type": ["eve", "religious", "religious", "religious"],
    })


def test_all_feature_columns_exist(hourly, holidays):
    df = build_features(hourly, holidays)
    assert set(FEATURE_COLUMNS) <= set(df.columns)


def test_lags_point_to_the_past(hourly, holidays):
    # consumption increases by 1 each hour -> lag_k must be exactly value - k
    df = build_features(hourly, holidays)
    assert (df["consumption_mwh"] - df["lag_48h"] == 48).all()
    assert (df["consumption_mwh"] - df["lag_168h"] == 168).all()
    # mean of 2..8 days earlier = 5 days earlier on a linear series
    assert np.allclose(df["consumption_mwh"] - df["same_hour_mean_7d"], 5 * 24)


def test_no_lag_shorter_than_48_hours(hourly, holidays):
    """Leakage guard: changing the last 47 hours must not change any lag of the last hour."""
    base = build_features(hourly, holidays).iloc[-1]
    changed = hourly.copy()
    changed.loc[changed.index[-47:], "consumption_mwh"] = -1  # garbage in the "unknown" window
    after = build_features(changed, holidays).iloc[-1]
    lag_cols = ["lag_48h", "lag_168h", "same_hour_mean_7d"]
    assert (base[lag_cols] == after[lag_cols]).all()


def test_bayram_distance(hourly, holidays):
    df = build_features(hourly, holidays).set_index("ts_tr")
    assert df.loc["2025-03-30 12:00", "is_religious_holiday"] == 1
    assert df.loc["2025-03-29 12:00", "is_eve"] == 1
    assert df.loc["2025-03-28 12:00", "days_until_bayram"] == 2
    assert df.loc["2025-04-03 12:00", "days_since_bayram"] == 2
    assert df.loc["2025-03-31 12:00", "days_until_bayram"] == 0


def test_heating_and_cooling_degree(hourly, holidays):
    hourly["temp_weighted_c"] = [10.0, 30.0, 20.0] * (len(hourly) // 3)
    df = build_features(hourly, holidays)
    row = df[df["temp_c"] == 10.0].iloc[0]
    assert (row["heating_degree"], row["cooling_degree"]) == (8.0, 0.0)
    row = df[df["temp_c"] == 30.0].iloc[0]
    assert (row["heating_degree"], row["cooling_degree"]) == (0.0, 6.0)


def test_metrics():
    y, p = [100, 200], [110, 180]
    assert mape(y, p) == pytest.approx(10.0)       # (10% + 10%) / 2
    assert mae(y, p) == pytest.approx(15.0)
    assert rmse(y, p) == pytest.approx(np.sqrt((100 + 400) / 2))
