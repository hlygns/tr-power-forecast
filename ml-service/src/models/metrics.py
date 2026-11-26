"""Forecast error metrics."""

import numpy as np
import pandas as pd


def mape(y_true, y_pred) -> float:
    """Mean Absolute Percentage Error, in %. Main metric (scale-free, easy to explain)."""
    y_true, y_pred = np.asarray(y_true, float), np.asarray(y_pred, float)
    return float(np.mean(np.abs((y_true - y_pred) / y_true)) * 100)


def mae(y_true, y_pred) -> float:
    """Mean Absolute Error, in MWh."""
    y_true, y_pred = np.asarray(y_true, float), np.asarray(y_pred, float)
    return float(np.mean(np.abs(y_true - y_pred)))


def rmse(y_true, y_pred) -> float:
    """Root Mean Squared Error, in MWh. Punishes large misses more than MAE."""
    y_true, y_pred = np.asarray(y_true, float), np.asarray(y_pred, float)
    return float(np.sqrt(np.mean((y_true - y_pred) ** 2)))


def assign_day_group(df: pd.DataFrame) -> pd.Series:
    """Group hours for error reporting: bayram, after-bayram, official holiday, normal.

    Needs columns: day_type, lag_48h_was_holiday, lag_168h_was_holiday.
    """
    is_bayram = df["day_type"].isin(["religious_holiday", "eve"])
    after_bayram = (df["lag_48h_was_holiday"] == 1) | (df["lag_168h_was_holiday"] == 1)
    is_official = df["day_type"] == "official_holiday"
    return pd.Series(
        np.select(
            [is_bayram, after_bayram, is_official],
            ["1_bayram_ve_arife", "2_bayram_sonrasi", "3_resmi_tatil"],
            default="4_normal_gun",
        ),
        index=df.index,
    )


def evaluate(df: pd.DataFrame, y_col: str, pred_cols: list[str], by: str | None = None) -> pd.DataFrame:
    """Metrics table: one row per prediction column (and per group if `by` is given)."""
    rows = []
    groups = df.groupby(by, observed=True) if by else [("all", df)]
    for group, g in groups:
        for col in pred_cols:
            rows.append({
                "group": group,
                "model": col,
                "hours": len(g),
                "MAPE_%": round(mape(g[y_col], g[col]), 2),
                "MAE_MWh": round(mae(g[y_col], g[col]), 0),
                "RMSE_MWh": round(rmse(g[y_col], g[col]), 0),
            })
    out = pd.DataFrame(rows)
    return out.drop(columns="group") if by is None else out
