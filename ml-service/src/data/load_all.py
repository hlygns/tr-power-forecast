"""Load all historical data into PostgreSQL without opening a notebook.

Same steps as notebooks/01_veri_toplama.ipynb:
    python -m src.data.load_all                 # 2019-01-01 .. yesterday
    python -m src.data.load_all --start 2024-01-01

Safe to re-run: every load is an upsert.
"""

import argparse
from datetime import date, datetime, timedelta, timezone

import pandas as pd

from src.data.db import get_engine, upsert_dataframe
from src.data.epias_consumption import fetch_consumption
from src.data.holiday_calendar import build_holiday_calendar
from src.data.open_meteo import fetch_historical_temperature

DEFAULT_START = date(2019, 1, 1)


def main(start: date) -> None:
    engine = get_engine()
    end = datetime.now(timezone(timedelta(hours=3))).date() - timedelta(days=1)  # yesterday, Türkiye time
    print(f"Loading {start} -> {end}")

    consumption = fetch_consumption(start, end)
    print(f"hourly_consumption: {upsert_dataframe(consumption, 'hourly_consumption', ['ts_utc'], engine):,} rows")

    cities = pd.read_sql("SELECT city_name, latitude, longitude FROM cities", engine)
    # one day earlier: local midnight is 21:00 UTC of the previous day
    weather = fetch_historical_temperature(cities, start - timedelta(days=1), end)
    print(f"hourly_weather: {upsert_dataframe(weather, 'hourly_weather', ['ts_utc', 'city_name', 'is_forecast'], engine):,} rows")

    holidays = build_holiday_calendar(start.year, end.year + 1)
    print(f"holidays: {upsert_dataframe(holidays, 'holidays', ['holiday_date', 'holiday_name'], engine)} rows")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Load EPİAŞ, Open-Meteo and holiday data into PostgreSQL.")
    parser.add_argument("--start", type=date.fromisoformat, default=DEFAULT_START)
    main(parser.parse_args().start)
