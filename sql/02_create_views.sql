-- =====================================================================
-- 02_create_views.sql
-- Analysis-ready views. Used by the exploration notebook and Power BI.
-- Safe to re-run (CREATE OR REPLACE).
-- =====================================================================

-- National temperature = population-weighted average of the 5 cities.
-- Only hours where all 5 cities have a value are kept, so the average
-- is never silently based on fewer cities.
CREATE OR REPLACE VIEW v_weighted_temperature AS
SELECT
    w.ts_utc,
    ROUND(SUM(w.temperature_c * c.population) / SUM(c.population), 2) AS temp_weighted_c
FROM hourly_weather w
JOIN cities c USING (city_name)
WHERE NOT w.is_forecast
GROUP BY w.ts_utc
HAVING COUNT(*) = (SELECT COUNT(*) FROM cities);


-- One row per local date with the "strongest" holiday type of that day.
-- Priority: religious > official > eve (e.g. if a date is both, it counts as religious).
CREATE OR REPLACE VIEW v_holiday_day AS
SELECT DISTINCT ON (holiday_date)
    holiday_date,
    holiday_type,
    holiday_name
FROM holidays
ORDER BY holiday_date,
         CASE holiday_type WHEN 'religious' THEN 1 WHEN 'official' THEN 2 ELSE 3 END;


-- Main hourly view: consumption + calendar + temperature + day type, in Türkiye local time.
CREATE OR REPLACE VIEW v_hourly AS
WITH base AS (
    SELECT
        hc.ts_utc,
        hc.ts_utc AT TIME ZONE 'Europe/Istanbul' AS ts_tr,
        hc.consumption_mwh
    FROM hourly_consumption hc
)
SELECT
    b.ts_utc,
    b.ts_tr,
    b.ts_tr::date                              AS date_tr,
    EXTRACT(YEAR   FROM b.ts_tr)::int          AS year,
    EXTRACT(MONTH  FROM b.ts_tr)::int          AS month,
    EXTRACT(HOUR   FROM b.ts_tr)::int          AS hour,
    EXTRACT(ISODOW FROM b.ts_tr)::int          AS iso_dow,      -- 1 = Monday ... 7 = Sunday
    b.consumption_mwh,
    t.temp_weighted_c,
    h.holiday_type,
    h.holiday_name,
    CASE
        WHEN h.holiday_type = 'religious'            THEN 'religious_holiday'
        WHEN h.holiday_type = 'official'             THEN 'official_holiday'
        WHEN h.holiday_type = 'eve'                  THEN 'eve'
        WHEN EXTRACT(ISODOW FROM b.ts_tr) IN (6, 7)  THEN 'weekend'
        ELSE 'workday'
    END                                        AS day_type
FROM base b
LEFT JOIN v_weighted_temperature t ON t.ts_utc = b.ts_utc
LEFT JOIN v_holiday_day h          ON h.holiday_date = b.ts_tr::date;


-- Daily view: totals and averages per local date (only complete 24-hour days).
CREATE OR REPLACE VIEW v_daily AS
SELECT
    date_tr,
    MIN(year)                                  AS year,
    MIN(month)                                 AS month,
    MIN(iso_dow)                               AS iso_dow,
    MIN(day_type)                              AS day_type,
    MIN(holiday_name)                          AS holiday_name,
    ROUND(SUM(consumption_mwh) / 1000, 2)      AS consumption_gwh,
    ROUND(MAX(consumption_mwh), 0)             AS peak_mwh,
    ROUND(AVG(temp_weighted_c), 2)             AS temp_avg_c,
    ROUND(MIN(temp_weighted_c), 2)             AS temp_min_c,
    ROUND(MAX(temp_weighted_c), 2)             AS temp_max_c
FROM v_hourly
GROUP BY date_tr
HAVING COUNT(*) = 24;


-- ---------------------------------------------------------------------
-- Analysis period for the exploratory analysis (sql/03-07, Power BI).
-- The database holds data from 2019 (the model needs the extra winters),
-- but 2020-2021 were distorted by COVID lockdowns. Exploratory findings
-- describe "normal" behaviour, so they use 2022 onwards only.
-- Change the date here once and every analysis follows.
-- ---------------------------------------------------------------------
CREATE OR REPLACE VIEW v_hourly_analysis AS
SELECT * FROM v_hourly WHERE date_tr >= DATE '2022-01-01';

CREATE OR REPLACE VIEW v_daily_analysis AS
SELECT * FROM v_daily WHERE date_tr >= DATE '2022-01-01';
