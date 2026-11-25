"""Build the Türkiye holiday calendar from the `holidays` library."""

import holidays
import pandas as pd

# Keywords (Turkish names) that mark religious holidays
RELIGIOUS_KEYWORDS = ("Ramazan Bayramı", "Kurban Bayramı")


def build_holiday_calendar(start_year: int, end_year: int) -> pd.DataFrame:
    """Return columns: holiday_date, holiday_name, holiday_type, is_half_day.

    holiday_type: 'religious' (bayram days), 'official' (national days),
                  'eve' (half days: arife and 28 Ekim afternoon)
    """
    years = range(start_year, end_year + 1)
    rows = []

    public = holidays.Turkey(years=years, categories="public", language="tr")
    for day, name in public.items():
        is_religious = any(k in name for k in RELIGIOUS_KEYWORDS)
        rows.append((day, name, "religious" if is_religious else "official", False))

    half_day = holidays.Turkey(years=years, categories="half_day", language="tr")
    for day, name in half_day.items():
        rows.append((day, name, "eve", True))

    df = pd.DataFrame(rows, columns=["holiday_date", "holiday_name", "holiday_type", "is_half_day"])
    return df.sort_values("holiday_date").reset_index(drop=True)
