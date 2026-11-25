"""Fetch hourly real-time consumption from the EPİAŞ Transparency Platform."""

from datetime import date

import pandas as pd
import requests
from requests.adapters import HTTPAdapter
from urllib3.util.retry import Retry

from src.data.epias_auth import get_tgt, load_credentials

CONSUMPTION_URL = (
    "https://seffaflik.epias.com.tr/electricity-service"
    "/v1/consumption/data/realtime-consumption"
)
# Tested: a 1-year range works, a 2-year range returns HTTP 400.
# So we request one calendar year at a time.


def _session_with_retry() -> requests.Session:
    """Session that retries on network errors and 5xx/429 responses."""
    retry = Retry(
        total=5,
        backoff_factor=2,  # waits 2s, 4s, 8s, ...
        status_forcelist=[429, 500, 502, 503, 504],
        allowed_methods=["POST"],
    )
    session = requests.Session()
    session.mount("https://", HTTPAdapter(max_retries=retry))
    return session


def _year_chunks(start: date, end: date):
    """Split [start, end] into calendar-year ranges."""
    for year in range(start.year, end.year + 1):
        yield max(start, date(year, 1, 1)), min(end, date(year, 12, 31))


def fetch_consumption(start: date, end: date) -> pd.DataFrame:
    """Return hourly consumption between start and end (inclusive, local dates).

    Columns: ts_utc (UTC timestamp), consumption_mwh
    """
    tgt = get_tgt(*load_credentials())
    session = _session_with_retry()
    frames = []

    for chunk_start, chunk_end in _year_chunks(start, end):
        body = {
            # EPİAŞ expects Türkiye local time with explicit offset
            "startDate": f"{chunk_start}T00:00:00+03:00",
            "endDate": f"{chunk_end}T23:00:00+03:00",
        }
        response = session.post(CONSUMPTION_URL, json=body, headers={"TGT": tgt}, timeout=120)
        response.raise_for_status()
        items = response.json().get("items", [])
        print(f"{chunk_start} -> {chunk_end}: {len(items)} rows")
        frames.append(pd.DataFrame(items))

    df = pd.concat(frames, ignore_index=True)
    df = pd.DataFrame({
        "ts_utc": pd.to_datetime(df["date"], utc=True),  # "+03:00" -> converted to UTC
        "consumption_mwh": df["consumption"].astype(float),
    })
    return df.drop_duplicates("ts_utc").sort_values("ts_utc").reset_index(drop=True)
