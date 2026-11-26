"""API and predictor tests.

They do NOT need the database or a real trained model: a tiny model is
trained on synthetic data and saved to a temporary folder.
"""

import json
from datetime import date

import lightgbm as lgb
import numpy as np
import pandas as pd
import pytest
from fastapi.testclient import TestClient

from src.features.build_features import FEATURE_COLUMNS
from src.models.predictor import HISTORY_HOURS, Predictor, history_window

TARGET_DATE = date(2026, 11, 27)


@pytest.fixture(scope="module")
def models_dir(tmp_path_factory):
    """Save a small model + metadata in the same layout as training/train.py."""
    root = tmp_path_factory.mktemp("models")
    rng = np.random.default_rng(0)
    X = pd.DataFrame(rng.random((500, len(FEATURE_COLUMNS))), columns=FEATURE_COLUMNS)
    y = 30000 + 10000 * X["lag_168h"]
    # native LightGBM API: the service image does not install scikit-learn
    booster = lgb.train({"objective": "regression", "verbose": -1}, lgb.Dataset(X, y), num_boost_round=20)

    version_dir = root / "v-test"
    version_dir.mkdir()
    booster.save_model(version_dir / "model.txt")
    (version_dir / "metadata.json").write_text(json.dumps({
        "model_version": "v-test", "trained_at_utc": "2026-01-01T00:00:00+00:00",
        "feature_columns": FEATURE_COLUMNS, "best_iteration": 20, "data": {},
        "valid_metrics": {}, "test_metrics": {"all": {"mape": 2.0}}, "notes": "test model",
    }))
    (root / "LATEST").write_text("v-test")
    return root


@pytest.fixture
def client(models_dir, monkeypatch):
    import app.main as main
    monkeypatch.setattr(main, "MODELS_DIR", models_dir)
    monkeypatch.setattr(main, "MODEL_VERSION", None)
    with TestClient(main.app) as c:  # "with" runs the startup (model loading)
        yield c


def valid_body():
    return {
        "target_date": TARGET_DATE.isoformat(),
        "temperature_c": [10.0] * 24,
        "history_mwh": [38000.0] * HISTORY_HOURS,
    }


# ---------- predictor ----------

def test_history_window_follows_48_hour_rule():
    first, last = history_window(TARGET_DATE)
    assert (first, last) == (date(2026, 11, 19), date(2026, 11, 25))
    assert HISTORY_HOURS == 168


def test_predictor_returns_24_hours(models_dir):
    predictor = Predictor.from_models_dir(models_dir)
    result = predictor.predict(TARGET_DATE, [10.0] * 24, [38000.0] * HISTORY_HOURS)
    assert len(result) == 24
    assert list(result["hour"]) == list(range(24))
    # local midnight 27 Nov (UTC+3) = 26 Nov 21:00 UTC
    assert result["ts_utc"].iloc[0] == pd.Timestamp("2026-11-26 21:00", tz="UTC")


def test_predictor_rejects_wrong_lengths(models_dir):
    predictor = Predictor.from_models_dir(models_dir)
    with pytest.raises(ValueError):
        predictor.predict(TARGET_DATE, [10.0] * 23, [38000.0] * HISTORY_HOURS)
    with pytest.raises(ValueError):
        predictor.predict(TARGET_DATE, [10.0] * 24, [38000.0] * 100)


# ---------- API ----------

def test_health(client):
    body = client.get("/health").json()
    assert body["status"] == "ok"
    assert body["model_version"] == "v-test"


def test_model_info(client):
    body = client.get("/model-info").json()
    assert body["model_version"] == "v-test"
    assert body["test_metrics"]["all"]["mape"] == 2.0


def test_predict_ok(client):
    response = client.post("/predict", json=valid_body())
    assert response.status_code == 200
    body = response.json()
    assert body["model_version"] == "v-test"
    assert len(body["predictions"]) == 24
    assert body["history_window"] == ["2026-11-19", "2026-11-25"]


@pytest.mark.parametrize("field, value", [
    ("temperature_c", [10.0] * 23),             # not 24 values
    ("history_mwh", [38000.0] * 167),           # not 168 values
    ("history_mwh", [-1.0] * HISTORY_HOURS),    # negative consumption
    ("target_date", "not-a-date"),
])
def test_predict_rejects_bad_input(client, field, value):
    body = valid_body() | {field: value}
    assert client.post("/predict", json=body).status_code == 422


def test_service_reports_missing_model(tmp_path, monkeypatch):
    import app.main as main
    monkeypatch.setattr(main, "MODELS_DIR", tmp_path)  # empty folder, no LATEST
    with TestClient(main.app) as c:
        health = c.get("/health")
        assert health.status_code == 503
        assert health.json()["status"] == "degraded"
        assert c.post("/predict", json=valid_body()).status_code == 503
