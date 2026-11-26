-- =====================================================================
-- 03_data_quality.sql
-- Question: Is the data complete and plausible before we model it?
-- Each query starts with "-- name: <id>" so the notebook can run them one by one.
-- =====================================================================

-- name: missing_hours
-- Build every expected hour between first and last timestamp and count the gaps.
WITH bounds AS (
    SELECT MIN(ts_utc) AS first_ts, MAX(ts_utc) AS last_ts FROM hourly_consumption
),
expected AS (
    SELECT generate_series(first_ts, last_ts, interval '1 hour') AS ts_utc FROM bounds
)
SELECT
    (SELECT COUNT(*) FROM expected)                                   AS expected_hours,
    (SELECT COUNT(*) FROM hourly_consumption)                         AS actual_hours,
    (SELECT COUNT(*) FROM expected e
      WHERE NOT EXISTS (SELECT 1 FROM hourly_consumption c WHERE c.ts_utc = e.ts_utc)) AS missing_hours;


-- name: value_checks
-- Zero/negative values and the overall range.
SELECT
    COUNT(*) FILTER (WHERE consumption_mwh <= 0)  AS zero_or_negative,
    MIN(consumption_mwh)                          AS min_mwh,
    MAX(consumption_mwh)                          AS max_mwh,
    ROUND(AVG(consumption_mwh), 0)                AS avg_mwh
FROM hourly_consumption;


-- name: outlier_summary
-- An hour is "unusual" if it differs more than 25% from its reference:
-- the average of the same hour on the same weekday, on NORMAL days
-- (no holiday/eve) within ±3 weeks. Holidays are kept out of the
-- reference so a nearby bayram does not distort it.
-- Then: on which day types do unusual hours happen?
WITH ref AS (
    SELECT h.ts_utc, AVG(n.consumption_mwh) AS ref_mwh
    FROM v_hourly_analysis h
    JOIN v_hourly_analysis n
      ON n.hour = h.hour
     AND n.iso_dow = h.iso_dow
     AND n.date_tr BETWEEN h.date_tr - 21 AND h.date_tr + 21
     AND n.date_tr <> h.date_tr
     AND n.day_type IN ('workday', 'weekend')
    GROUP BY h.ts_utc
)
SELECT
    h.day_type,
    COUNT(*)                                                               AS hours,
    COUNT(*) FILTER (WHERE ABS(h.consumption_mwh / r.ref_mwh - 1) > 0.25)  AS unusual_hours,
    ROUND(100.0 * COUNT(*) FILTER (WHERE ABS(h.consumption_mwh / r.ref_mwh - 1) > 0.25) / COUNT(*), 2) AS unusual_pct
FROM v_hourly_analysis h
JOIN ref r USING (ts_utc)
GROUP BY h.day_type
ORDER BY unusual_pct DESC;


-- name: outlier_days_not_holiday
-- Days NOT in the holiday table that still differ >10% from their
-- reference (same weekday, normal days, ±3 weeks).
-- Candidates: days next to a bayram ("köprü" / extended leave) or data problems.
WITH ref AS (
    SELECT d.date_tr, AVG(n.consumption_gwh) AS ref_gwh
    FROM v_daily_analysis d
    JOIN v_daily_analysis n
      ON n.iso_dow = d.iso_dow
     AND n.date_tr BETWEEN d.date_tr - 21 AND d.date_tr + 21
     AND n.date_tr <> d.date_tr
     AND n.day_type IN ('workday', 'weekend')
    GROUP BY d.date_tr
)
SELECT
    d.date_tr,
    TO_CHAR(d.date_tr, 'Dy')                                   AS weekday,
    d.day_type,
    d.consumption_gwh,
    ROUND(r.ref_gwh, 1)                                        AS ref_gwh,
    ROUND(100 * (d.consumption_gwh / r.ref_gwh - 1), 1)        AS diff_pct,
    (SELECT h.holiday_name || ' (' || (h.holiday_date - d.date_tr) || ' gün)'
       FROM holidays h
      WHERE h.holiday_type = 'religious'
        AND h.holiday_date BETWEEN d.date_tr - 5 AND d.date_tr + 5
      ORDER BY ABS(h.holiday_date - d.date_tr)
      LIMIT 1)                                                 AS nearest_bayram
FROM v_daily_analysis d
JOIN ref r USING (date_tr)
WHERE d.day_type IN ('workday', 'weekend')
  AND ABS(d.consumption_gwh / r.ref_gwh - 1) > 0.10
ORDER BY ABS(d.consumption_gwh / r.ref_gwh - 1) DESC
LIMIT 20;


-- name: weather_checks
-- Missing values and plausible temperature range per city.
SELECT
    city_name,
    COUNT(*)                                       AS hours,
    COUNT(*) FILTER (WHERE temperature_c IS NULL)  AS null_values,
    MIN(temperature_c)                             AS min_c,
    MAX(temperature_c)                             AS max_c,
    ROUND(AVG(temperature_c), 1)                   AS avg_c
FROM hourly_weather
WHERE NOT is_forecast
GROUP BY city_name
ORDER BY city_name;
