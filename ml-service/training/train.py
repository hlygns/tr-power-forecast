"""Train the LightGBM model offline and save it with a version number.

Usage (from ml-service/):
    python -m training.train

Steps (same decisions as notebooks/04_lightgbm.ipynb):
  1. Load hourly data (2019+) and holidays from PostgreSQL, build features.
  2. Train on TRAIN with early stopping on VALID -> pick the number of trees.
  3. Retrain on TRAIN + VALID with that number of trees (final model).
  4. Evaluate ONCE on TEST (overall and per day group) for the model card.
  5. Save to models/<version>/ : model.txt + metadata.json, and update models/LATEST.
"""

import argparse
import json
import platform
from datetime import datetime, timezone
from pathlib import Path

import lightgbm as lgb
import pandas as pd

from src.data.db import get_engine
from src.features.build_features import FEATURE_COLUMNS, TARGET, build_features
from src.models.metrics import assign_day_group, mae, mape, rmse
from src.models.splits import TEST_START, TRAIN_END, VALID_END, VALID_START, assign_split

MODELS_DIR = Path(__file__).resolve().parents[1] / "models"

PARAMS = dict(
    objective="regression",
    learning_rate=0.05,
    num_leaves=31,
    n_estimators=5000,  # upper bound; early stopping picks the real number
    random_state=42,
    verbose=-1,
)


def load_dataset() -> pd.DataFrame:
    engine = get_engine()
    hourly = pd.read_sql(
        "SELECT ts_utc, ts_tr, date_tr, consumption_mwh, temp_weighted_c, day_type "
        "FROM v_hourly ORDER BY ts_utc",
        engine,
    )
    holidays = pd.read_sql("SELECT holiday_date, holiday_type FROM holidays", engine)
    df = build_features(hourly, holidays)
    df["split"] = assign_split(df["date_tr"])
    return df


def metrics(y_true, y_pred) -> dict:
    return {"mape": round(mape(y_true, y_pred), 3), "mae": round(mae(y_true, y_pred), 1),
            "rmse": round(rmse(y_true, y_pred), 1), "hours": int(len(y_true))}


def main(models_dir: Path) -> str:
    df = load_dataset()
    train, valid, test = (df[df["split"] == s] for s in ("train", "valid", "test"))
    print(f"train {len(train):,} | valid {len(valid):,} | test {len(test):,} hours")

    # 1) choose the number of trees with early stopping on validation
    selector = lgb.LGBMRegressor(**PARAMS)
    selector.fit(
        train[FEATURE_COLUMNS], train[TARGET],
        eval_X=(valid[FEATURE_COLUMNS],), eval_y=(valid[TARGET],),
        callbacks=[lgb.early_stopping(100, verbose=False)],
    )
    best_iteration = selector.best_iteration_
    valid_metrics = metrics(valid[TARGET], selector.predict(valid[FEATURE_COLUMNS]))
    print(f"best iteration: {best_iteration} | valid MAPE: {valid_metrics['mape']:.2f}%")

    # 2) final model on train + valid
    final_params = {**PARAMS, "n_estimators": best_iteration}
    train_valid = pd.concat([train, valid])
    model = lgb.LGBMRegressor(**final_params)
    model.fit(train_valid[FEATURE_COLUMNS], train_valid[TARGET])

    # 3) one look at the test set
    test_pred = model.predict(test[FEATURE_COLUMNS])
    groups = assign_day_group(test)
    test_metrics = {"all": metrics(test[TARGET], test_pred)}
    for group in sorted(groups.unique()):
        mask = (groups == group).values
        test_metrics[group] = metrics(test[TARGET][mask], test_pred[mask])
    test_metrics["baseline_seasonal_naive_168h"] = metrics(test[TARGET], test["lag_168h"])
    print(f"test MAPE: {test_metrics['all']['mape']:.2f}% "
          f"(seasonal naive: {test_metrics['baseline_seasonal_naive_168h']['mape']:.2f}%)")

    # 4) save: text model (portable, human-readable) + metadata
    trained_at = datetime.now(timezone.utc)
    version = trained_at.strftime("v%Y%m%d-%H%M%S")
    out_dir = models_dir / version
    out_dir.mkdir(parents=True, exist_ok=False)
    model.booster_.save_model(out_dir / "model.txt")

    metadata = {
        "model_version": version,
        "trained_at_utc": trained_at.isoformat(timespec="seconds"),
        "feature_columns": FEATURE_COLUMNS,
        "target": TARGET,
        "params": final_params,
        "best_iteration": best_iteration,
        "data": {
            "first_date": str(df["date_tr"].min()),
            "last_date": str(df["date_tr"].max()),
            "train_end": str(TRAIN_END.date()),
            "valid": [str(VALID_START.date()), str(VALID_END.date())],
            "test_start": str(TEST_START.date()),
            "final_model_trained_on": "train + valid",
        },
        "valid_metrics": valid_metrics,
        "test_metrics": test_metrics,
        "notes": "Training uses OBSERVED temperature; live predictions use the weather FORECAST.",
        "environment": {"python": platform.python_version(), "lightgbm": lgb.__version__},
    }
    (out_dir / "metadata.json").write_text(json.dumps(metadata, indent=2, ensure_ascii=False), encoding="utf-8")
    (models_dir / "LATEST").write_text(version, encoding="utf-8")
    print(f"saved -> {out_dir}  (LATEST = {version})")
    return version


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Train and save a versioned LightGBM model.")
    parser.add_argument("--models-dir", type=Path, default=MODELS_DIR)
    args = parser.parse_args()
    main(args.models_dir)
