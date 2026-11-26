"""Feature engineering for next-day hourly consumption forecasting.

LEAKAGE RULE: the forecast is made today in the afternoon for tomorrow.
Consumption is known only up to a few hours before "now", so for any hour
of tomorrow the most recent safely known value is 48 hours earlier.
Every lag below is therefore >= 48 hours.
"""

import numpy as np
import pandas as pd

TARGET = "consumption_mwh"

HEATING_BASE_C = 18.0  # below this, heating demand starts (see findings.md)
COOLING_BASE_C = 24.0  # above this, cooling (AC) demand starts
BAYRAM_DISTANCE_CAP = 10  # days; further away than this counts as "far"

FEATURE_COLUMNS = [
    # calendar
    "hour", "iso_dow", "month", "day_of_year", "is_weekend",
    # holidays
    "is_religious_holiday", "is_official_holiday", "is_eve",
    "days_until_bayram", "days_since_bayram",
    # weather
    "temp_c", "heating_degree", "cooling_degree", "temp_daily_avg_c",
    # lags (all >= 48 h)
    "lag_48h", "lag_168h", "same_hour_mean_7d",
    "lag_48h_was_holiday", "lag_168h_was_holiday",
]


def _lag(series: pd.Series, hours: int) -> pd.Series:
    """Value `hours` earlier, looked up by timestamp (not by row position),
    so a missing hour can never silently shift the data."""
    shifted = series.copy()
    shifted.index = shifted.index + pd.Timedelta(hours=hours)
    return shifted.reindex(series.index)


def add_calendar_features(df: pd.DataFrame) -> pd.DataFrame:
    ts = df["ts_tr"]
    df["hour"] = ts.dt.hour
    df["iso_dow"] = ts.dt.day_of_week + 1  # 1 = Monday ... 7 = Sunday
    df["month"] = ts.dt.month
    df["day_of_year"] = ts.dt.day_of_year
    df["is_weekend"] = (df["iso_dow"] >= 6).astype(int)
    return df


def add_holiday_features(df: pd.DataFrame, holidays: pd.DataFrame) -> pd.DataFrame:
    """holidays: columns holiday_date, holiday_type (from the holidays table)."""
    hol = holidays.assign(holiday_date=pd.to_datetime(holidays["holiday_date"]))
    date = df["ts_tr"].dt.normalize()

    for col, htype in [("is_religious_holiday", "religious"),
                       ("is_official_holiday", "official"),
                       ("is_eve", "eve")]:
        dates = set(hol.loc[hol["holiday_type"] == htype, "holiday_date"])
        df[col] = date.isin(dates).astype(int)

    # Distance to the nearest bayram day (findings: days next to a bayram
    # also drop -> "köprü" effect). 0 on bayram days, capped far away.
    bayram_days = np.sort(hol.loc[hol["holiday_type"] == "religious", "holiday_date"].unique())
    d = date.values
    idx_next = np.searchsorted(bayram_days, d, side="left")   # first bayram day >= date
    idx_prev = np.searchsorted(bayram_days, d, side="right") - 1  # last bayram day <= date

    until = np.full(len(d), BAYRAM_DISTANCE_CAP, dtype=float)
    ok = idx_next < len(bayram_days)
    until[ok] = (bayram_days[idx_next[ok]] - d[ok]) / np.timedelta64(1, "D")

    since = np.full(len(d), BAYRAM_DISTANCE_CAP, dtype=float)
    ok = idx_prev >= 0
    since[ok] = (d[ok] - bayram_days[idx_prev[ok]]) / np.timedelta64(1, "D")

    df["days_until_bayram"] = np.minimum(until, BAYRAM_DISTANCE_CAP).astype(int)
    df["days_since_bayram"] = np.minimum(since, BAYRAM_DISTANCE_CAP).astype(int)
    return df


def add_weather_features(df: pd.DataFrame) -> pd.DataFrame:
    """Needs column temp_weighted_c (population-weighted national temperature).

    Training uses OBSERVED temperature; live forecasting will use the weather
    FORECAST. That difference is a known limitation (documented in README).
    """
    df["temp_c"] = df["temp_weighted_c"]
    df["heating_degree"] = (HEATING_BASE_C - df["temp_c"]).clip(lower=0)
    df["cooling_degree"] = (df["temp_c"] - COOLING_BASE_C).clip(lower=0)
    # Daily average: buildings heat up / cool down slowly, so the whole day matters
    df["temp_daily_avg_c"] = df.groupby(df["ts_tr"].dt.date)["temp_c"].transform("mean")
    return df


def add_lag_features(df: pd.DataFrame) -> pd.DataFrame:
    """All lags are >= 48 hours (see the leakage rule at the top)."""
    y = df.set_index("ts_utc")[TARGET]
    df["lag_48h"] = _lag(y, 48).values
    df["lag_168h"] = _lag(y, 168).values
    # Same hour on the 7 most recent known days: 2, 3, ..., 8 days earlier
    df["same_hour_mean_7d"] = np.mean([_lag(y, 24 * k).values for k in range(2, 9)], axis=0)

    # Was the lag value itself a holiday? Then it is a bad reference
    # (lesson from the outlier analysis in 02_kesif_analizi).
    special = df.set_index("ts_utc")[["is_religious_holiday", "is_eve"]].max(axis=1)
    df["lag_48h_was_holiday"] = _lag(special, 48).values
    df["lag_168h_was_holiday"] = _lag(special, 168).values
    return df


def build_features(hourly: pd.DataFrame, holidays: pd.DataFrame) -> pd.DataFrame:
    """hourly: columns ts_utc, ts_tr, consumption_mwh, temp_weighted_c (e.g. from v_hourly).

    Returns the input plus all FEATURE_COLUMNS. Rows without full lag history
    (the first 8 days) are dropped.
    """
    df = hourly.sort_values("ts_utc").reset_index(drop=True).copy()
    df = add_calendar_features(df)
    df = add_holiday_features(df, holidays)
    df = add_weather_features(df)
    df = add_lag_features(df)
    return df.dropna(subset=["lag_168h", "same_hour_mean_7d"]).reset_index(drop=True)
