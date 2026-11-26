-- =====================================================================
-- 05_seasonality.sql
-- Question: How does consumption change across months and years?
-- =====================================================================

-- name: monthly_by_year
-- Average daily consumption per month, one column per year.
SELECT
    month,
    ROUND(AVG(consumption_gwh) FILTER (WHERE year = 2022), 1) AS y2022,
    ROUND(AVG(consumption_gwh) FILTER (WHERE year = 2023), 1) AS y2023,
    ROUND(AVG(consumption_gwh) FILTER (WHERE year = 2024), 1) AS y2024,
    ROUND(AVG(consumption_gwh) FILTER (WHERE year = 2025), 1) AS y2025,
    ROUND(AVG(consumption_gwh) FILTER (WHERE year = 2026), 1) AS y2026
FROM v_daily_analysis
GROUP BY month
ORDER BY month;


-- name: yearly_totals
-- Yearly total and year-over-year change. Only full years are compared.
WITH yearly AS (
    SELECT year, COUNT(*) AS days, SUM(consumption_gwh) / 1000 AS total_twh, AVG(consumption_gwh) AS avg_daily_gwh
    FROM v_daily_analysis
    GROUP BY year
)
SELECT
    year,
    days,
    ROUND(total_twh, 1)                                                AS total_twh,
    ROUND(avg_daily_gwh, 1)                                            AS avg_daily_gwh,
    CASE WHEN days >= 365 AND LAG(days) OVER (ORDER BY year) >= 365
         THEN ROUND(100 * (total_twh / LAG(total_twh) OVER (ORDER BY year) - 1), 1)
    END                                                                AS yoy_pct
FROM yearly
ORDER BY year;


-- name: peak_and_low_days
-- The 5 highest and 5 lowest days with their temperature and day type.
(SELECT 'highest' AS kind, date_tr, day_type, holiday_name, consumption_gwh, temp_avg_c
 FROM v_daily_analysis ORDER BY consumption_gwh DESC LIMIT 5)
UNION ALL
(SELECT 'lowest', date_tr, day_type, holiday_name, consumption_gwh, temp_avg_c
 FROM v_daily_analysis ORDER BY consumption_gwh ASC LIMIT 5);
