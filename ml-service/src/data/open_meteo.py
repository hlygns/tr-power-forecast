"""Fetch historical hourly temperature from the Open-Meteo Archive API (no key needed)."""

from datetime import date

import pandas as pd
import requests
from requests.adapters import HTTPAdapter
from urllib3.util.retry import Retry

ARCHIVE_URL = "https://archive-api.open-meteo.com/v1/archive"


def fetch_historical_temperature(cities: pd.DataFrame, start: date, end: date) -> pd.DataFrame:
    """Hourly 2 m temperature for each city, one request per calendar year.

    cities: DataFrame with columns city_name, latitude, longitude
    Returns columns: ts_utc, city_name, temperature_c, is_forecast (False)
    """
    session = requests.Session()
    session.mount("https://", HTTPAdapter(max_retries=Retry(
        total=5, backoff_factor=2, status_forcelist=[429, 500, 502, 503, 504])))

    frames = []
    for year in range(start.year, end.year + 1):
        chunk_start = max(start, date(year, 1, 1))
        chunk_end = min(end, date(year, 12, 31))
        params = {
            # several locations in one request -> response is a list, same order
            "latitude": ",".join(str(x) for x in cities["latitude"]),
            "longitude": ",".join(str(x) for x in cities["longitude"]),
            "start_date": chunk_start.isoformat(),
            "end_date": chunk_end.isoformat(),
            "hourly": "temperature_2m",
            "timezone": "UTC",
        }
        response = session.get(ARCHIVE_URL, params=params, timeout=120)
        response.raise_for_status()
        results = response.json()

        for city_name, result in zip(cities["city_name"], results):
            hourly = result["hourly"]
            frames.append(pd.DataFrame({
                "ts_utc": pd.to_datetime(hourly["time"], utc=True),
                "city_name": city_name,
                "temperature_c": hourly["temperature_2m"],
            }))
        print(f"{chunk_start} -> {chunk_end}: {len(cities)} cities")

    df = pd.concat(frames, ignore_index=True)
    # The archive lags a few days behind today; those hours come back empty.
    df = df.dropna(subset=["temperature_c"])
    df["is_forecast"] = False
    return df.reset_index(drop=True)
