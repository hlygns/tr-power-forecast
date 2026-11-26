"""Load a saved model and make next-day predictions.

The predictor builds features with the SAME build_features() used in
training, so training and serving can never compute features differently.
"""

import json
from datetime import date, datetime, timedelta
from pathlib import Path
from zoneinfo import ZoneInfo

import lightgbm as lgb
import numpy as np
import pandas as pd

from src.data.holiday_calendar import build_holiday_calendar
from src.features.build_features import build_features

TR_TZ = ZoneInfo("Europe/Istanbul")
HISTORY_FIRST_DAY_OFFSET = 8  # history starts 8 days before the target day ...
HISTORY_LAST_DAY_OFFSET = 2   # ... and ends 2 days before (48-hour rule)
HISTORY_HOURS = (HISTORY_FIRST_DAY_OFFSET - HISTORY_LAST_DAY_OFFSET + 1) * 24  # 168


def history_window(target_date: date) -> tuple[date, date]:
    """Local dates whose consumption the caller must send for target_date."""
    return (target_date - timedelta(days=HISTORY_FIRST_DAY_OFFSET),
            target_date - timedelta(days=HISTORY_LAST_DAY_OFFSET))


def _local_hours(first_day: date, n_hours: int) -> pd.DataFrame:
    """n_hours consecutive local hours starting at first_day 00:00, with UTC timestamps."""
    start = datetime(first_day.year, first_day.month, first_day.day, tzinfo=TR_TZ)
    ts_local = pd.date_range(start, periods=n_hours, freq="h")
    return pd.DataFrame({
        "ts_utc": ts_local.tz_convert("UTC"),
        "ts_tr": ts_local.tz_localize(None),
    })


class Predictor:
    def __init__(self, model_dir: Path):
        self.model_dir = Path(model_dir)
        self.booster = lgb.Booster(model_file=str(self.model_dir / "model.txt"))
        self.metadata = json.loads((self.model_dir / "metadata.json").read_text(encoding="utf-8"))
        self.feature_columns: list[str] = self.metadata["feature_columns"]
        self.version: str = self.metadata["model_version"]

    @classmethod
    def from_models_dir(cls, models_dir: Path, version: str | None = None) -> "Predictor":
        """Load a specific version, or the one named in models_dir/LATEST."""
        models_dir = Path(models_dir)
        version = version or (models_dir / "LATEST").read_text(encoding="utf-8").strip()
        return cls(models_dir / version)

    def predict(self, target_date: date, temperature_c: list[float], history_mwh: list[float]) -> pd.DataFrame:
        """Predict the 24 hours of target_date.

        temperature_c: 24 hourly values (population-weighted forecast) for target_date
        history_mwh:   168 hourly values, from (target_date - 8 days) 00:00 to
                       (target_date - 2 days) 23:00, local time, in order.
        Returns columns: ts_utc, ts_tr, hour, predicted_mwh
        """
        if len(temperature_c) != 24:
            raise ValueError(f"temperature_c must have 24 values, got {len(temperature_c)}")
        if len(history_mwh) != HISTORY_HOURS:
            raise ValueError(f"history_mwh must have {HISTORY_HOURS} values, got {len(history_mwh)}")

        first_day, _ = history_window(target_date)
        history = _local_hours(first_day, HISTORY_HOURS).assign(
            consumption_mwh=np.asarray(history_mwh, float), temp_weighted_c=np.nan)
        # target day: consumption unknown (that is what we predict)
        target = _local_hours(target_date, 24).assign(
            consumption_mwh=np.nan, temp_weighted_c=np.asarray(temperature_c, float))
        # target-day rows are the last 24; the gap (target - 1 day) is never used by any feature
        frame = pd.concat([history, target], ignore_index=True)

        holidays = build_holiday_calendar(target_date.year - 1, target_date.year + 1)
        features = build_features(frame, holidays)
        features = features[features["ts_tr"].dt.date == target_date]
        if len(features) != 24:
            raise RuntimeError(f"expected 24 feature rows, got {len(features)}")

        predictions = self.booster.predict(features[self.feature_columns])
        out = features[["ts_utc", "ts_tr", "hour"]].reset_index(drop=True)  # keeps UTC timezone info
        out["predicted_mwh"] = np.round(predictions, 2)
        return out
