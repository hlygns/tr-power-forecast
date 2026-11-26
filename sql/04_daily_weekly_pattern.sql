-- =====================================================================
-- 04_daily_weekly_pattern.sql
-- Question: How does consumption change within a day and within a week?
-- Holidays and eves are excluded so they don't distort the "normal" pattern.
-- =====================================================================

-- name: hourly_profile
-- Average consumption per hour of day: workdays vs weekend days.
SELECT
    hour,
    ROUND(AVG(consumption_mwh) FILTER (WHERE day_type = 'workday'), 0)             AS workday_mwh,
    ROUND(AVG(consumption_mwh) FILTER (WHERE day_type = 'weekend' AND iso_dow = 6), 0) AS saturday_mwh,
    ROUND(AVG(consumption_mwh) FILTER (WHERE day_type = 'weekend' AND iso_dow = 7), 0) AS sunday_mwh
FROM v_hourly_analysis
GROUP BY hour
ORDER BY hour;


-- name: weekday_profile
-- Average daily consumption per weekday, and its difference to the workday average.
WITH per_dow AS (
    SELECT iso_dow, AVG(consumption_gwh) AS avg_gwh, COUNT(*) AS days
    FROM v_daily_analysis
    WHERE day_type IN ('workday', 'weekend')
    GROUP BY iso_dow
)
SELECT
    iso_dow,
    CASE iso_dow WHEN 1 THEN 'Pzt' WHEN 2 THEN 'Sal' WHEN 3 THEN 'Çar' WHEN 4 THEN 'Per'
                 WHEN 5 THEN 'Cum' WHEN 6 THEN 'Cmt' ELSE 'Paz' END              AS weekday,
    days,
    ROUND(avg_gwh, 1)                                                            AS avg_gwh,
    ROUND(100 * (avg_gwh / AVG(avg_gwh) FILTER (WHERE iso_dow <= 5) OVER () - 1), 1) AS vs_workday_avg_pct
FROM per_dow
ORDER BY iso_dow;


-- name: heatmap_dow_hour
-- Weekday x hour matrix (long format). The notebook pivots it into a heatmap;
-- Power BI can use it directly as a matrix visual.
SELECT
    iso_dow,
    hour,
    ROUND(AVG(consumption_mwh), 0) AS avg_mwh
FROM v_hourly_analysis
WHERE day_type IN ('workday', 'weekend')
GROUP BY iso_dow, hour
ORDER BY iso_dow, hour;
