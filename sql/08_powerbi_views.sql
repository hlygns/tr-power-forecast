-- =====================================================================
-- 08_powerbi_views.sql
-- One view per Power BI page (CLAUDE.md section 8). Times are Türkiye local.
-- Run AFTER the .NET API has started once (its migrations create the
-- forecasts / daily_accuracy tables these views read).
--   docker exec -i powerforecast-db psql -U <user> -d <db> < sql/08_powerbi_views.sql
-- =====================================================================

-- Page 1: tomorrow's (latest target day's) 24-hour live forecast
CREATE OR REPLACE VIEW pbi_next_day_forecast AS
WITH latest AS (
    SELECT DISTINCT ON (target_ts_utc) *
    FROM forecasts
    WHERE source = 'live'
    ORDER BY target_ts_utc, created_at DESC
)
SELECT
    (target_ts_utc AT TIME ZONE 'Europe/Istanbul')        AS ts_tr,
    (target_ts_utc AT TIME ZONE 'Europe/Istanbul')::date  AS date_tr,
    EXTRACT(HOUR FROM target_ts_utc AT TIME ZONE 'Europe/Istanbul')::int AS hour,
    predicted_mwh, lower_mwh, upper_mwh, model_version, created_at
FROM latest
WHERE (target_ts_utc AT TIME ZONE 'Europe/Istanbul')::date =
      (SELECT MAX((target_ts_utc AT TIME ZONE 'Europe/Istanbul')::date) FROM forecasts WHERE source = 'live');


-- Page 2: forecast vs actual, hourly. One row per hour: the live forecast if there is one,
-- otherwise the backfill forecast (made later with observed temperature).
CREATE OR REPLACE VIEW pbi_forecast_vs_actual AS
WITH best AS (
    SELECT DISTINCT ON (target_ts_utc) *
    FROM forecasts
    ORDER BY target_ts_utc, (source = 'live') DESC, created_at DESC
)
SELECT
    (b.target_ts_utc AT TIME ZONE 'Europe/Istanbul')        AS ts_tr,
    (b.target_ts_utc AT TIME ZONE 'Europe/Istanbul')::date  AS date_tr,
    EXTRACT(HOUR FROM b.target_ts_utc AT TIME ZONE 'Europe/Istanbul')::int AS hour,
    c.consumption_mwh                                       AS actual_mwh,
    b.predicted_mwh,
    b.predicted_mwh - c.consumption_mwh                     AS error_mwh,
    ROUND(100 * ABS(b.predicted_mwh - c.consumption_mwh) / NULLIF(c.consumption_mwh, 0), 3) AS abs_error_pct,
    b.source,
    b.model_version,
    h.day_type
FROM best b
LEFT JOIN hourly_consumption c ON c.ts_utc = b.target_ts_utc
LEFT JOIN v_hourly h           ON h.ts_utc = b.target_ts_utc;


-- Page 3: daily MAPE trend
CREATE OR REPLACE VIEW pbi_daily_accuracy AS
SELECT a.date, a.source, a.model_version, a.mape, a.mae, a.hours, d.day_type, d.holiday_name
FROM daily_accuracy a
LEFT JOIN v_daily d ON d.date_tr = a.date;


-- Page 4a: holiday effect (each holiday vs. same weekday normal days within ±3 weeks)
CREATE OR REPLACE VIEW pbi_holiday_effect AS
SELECT
    h.date_tr, h.year, h.day_type, h.holiday_name, h.consumption_gwh,
    ROUND(AVG(n.consumption_gwh), 1)                              AS baseline_gwh,
    ROUND(100 * (h.consumption_gwh / AVG(n.consumption_gwh) - 1), 1) AS diff_pct
FROM v_daily_analysis h
JOIN v_daily_analysis n
  ON n.iso_dow = h.iso_dow
 AND n.date_tr BETWEEN h.date_tr - 21 AND h.date_tr + 21
 AND n.day_type IN ('workday', 'weekend')
WHERE h.day_type IN ('religious_holiday', 'official_holiday', 'eve')
GROUP BY h.date_tr, h.year, h.day_type, h.holiday_name, h.consumption_gwh;


-- Page 4b: weekday x hour heatmap (normal days)
CREATE OR REPLACE VIEW pbi_heatmap_dow_hour AS
SELECT
    iso_dow,
    CASE iso_dow WHEN 1 THEN '1 Pzt' WHEN 2 THEN '2 Sal' WHEN 3 THEN '3 Çar' WHEN 4 THEN '4 Per'
                 WHEN 5 THEN '5 Cum' WHEN 6 THEN '6 Cmt' ELSE '7 Paz' END AS weekday,
    hour,
    ROUND(AVG(consumption_mwh), 0) AS avg_mwh
FROM v_hourly_analysis
WHERE day_type IN ('workday', 'weekend')
GROUP BY iso_dow, hour;

-- Page 4c: temperature vs consumption -> use v_daily_analysis directly (temp_avg_c, consumption_gwh, day_type)
