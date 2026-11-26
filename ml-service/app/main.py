"""FastAPI service: next-day hourly electricity consumption forecast for Türkiye.

Run locally (from ml-service/):
    uvicorn app.main:app --reload
Then open http://localhost:8000/docs
"""

import os
from contextlib import asynccontextmanager
from datetime import date, datetime
from pathlib import Path

from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import JSONResponse
from pydantic import BaseModel, Field, field_validator

from src.models.predictor import HISTORY_HOURS, Predictor, history_window

MODELS_DIR = Path(os.getenv("MODELS_DIR", Path(__file__).resolve().parents[1] / "models"))
MODEL_VERSION = os.getenv("MODEL_VERSION")  # empty -> use models/LATEST


@asynccontextmanager
async def lifespan(app: FastAPI):
    """Load the model once at startup, not on every request."""
    try:
        app.state.predictor = Predictor.from_models_dir(MODELS_DIR, MODEL_VERSION)
        app.state.load_error = None
    except Exception as exc:  # keep the service up so /health can report the problem
        app.state.predictor = None
        app.state.load_error = f"{type(exc).__name__}: {exc}"
    yield


app = FastAPI(
    title="Türkiye Power Forecast — ML service",
    description="Next-day hourly electricity consumption forecast (LightGBM).",
    version="1.0.0",
    lifespan=lifespan,
)


# ---------- request / response schemas ----------

class PredictRequest(BaseModel):
    target_date: date = Field(description="Local (Türkiye) date to forecast, e.g. 2026-11-27")
    temperature_c: list[float] = Field(
        min_length=24, max_length=24,
        description="24 hourly population-weighted temperature forecasts (°C) for target_date, hour 0..23 local time")
    history_mwh: list[float] = Field(
        min_length=HISTORY_HOURS, max_length=HISTORY_HOURS,
        description=f"{HISTORY_HOURS} hourly actual consumption values (MWh), local time, "
                    "from (target_date - 8 days) 00:00 to (target_date - 2 days) 23:00, in order")

    @field_validator("history_mwh")
    @classmethod
    def non_negative(cls, values: list[float]) -> list[float]:
        if any(v < 0 for v in values):
            raise ValueError("consumption values must be >= 0")
        return values

    model_config = {"json_schema_extra": {"example": {
        "target_date": "2026-11-27",
        "temperature_c": [8.0] * 24,
        "history_mwh": [38000.0] * HISTORY_HOURS,
    }}}


class HourlyPrediction(BaseModel):
    hour: int
    ts_utc: datetime
    predicted_mwh: float


class PredictResponse(BaseModel):
    target_date: date
    model_version: str
    history_window: tuple[date, date]
    predictions: list[HourlyPrediction]


def get_predictor(request: Request) -> Predictor:
    predictor = request.app.state.predictor
    if predictor is None:
        raise HTTPException(status_code=503, detail=f"Model not loaded: {request.app.state.load_error}")
    return predictor


# ---------- endpoints ----------

@app.get("/health")
def health(request: Request):
    """200 if a model is loaded, 503 otherwise (so Docker / the .NET client see the problem)."""
    predictor = request.app.state.predictor
    body = {
        "status": "ok" if predictor else "degraded",
        "model_loaded": predictor is not None,
        "model_version": predictor.version if predictor else None,
        "error": request.app.state.load_error,
    }
    return JSONResponse(body, status_code=200 if predictor else 503)


@app.get("/model-info")
def model_info(request: Request):
    """Model version, training date, data periods and test metrics."""
    meta = get_predictor(request).metadata
    return {k: meta[k] for k in (
        "model_version", "trained_at_utc", "feature_columns", "best_iteration",
        "data", "valid_metrics", "test_metrics", "notes")}


@app.post("/predict", response_model=PredictResponse)
def predict(body: PredictRequest, request: Request):
    """Forecast the 24 hours of target_date."""
    predictor = get_predictor(request)
    try:
        result = predictor.predict(body.target_date, body.temperature_c, body.history_mwh)
    except ValueError as exc:
        raise HTTPException(status_code=422, detail=str(exc))
    return PredictResponse(
        target_date=body.target_date,
        model_version=predictor.version,
        history_window=history_window(body.target_date),
        predictions=[HourlyPrediction(hour=int(r.hour), ts_utc=r.ts_utc, predicted_mwh=float(r.predicted_mwh))
                     for r in result.itertuples()],
    )
