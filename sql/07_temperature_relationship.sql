-- =====================================================================
-- 07_temperature_relationship.sql
-- Question: How does temperature affect consumption?
-- Expectation: a "U" shape -> heating on cold days, cooling (AC) on hot days.
-- Only normal workdays are used, so holidays/weekends don't mix in.
-- =====================================================================

-- name: temperature_bins
-- Daily consumption by 2 °C bins of daily average temperature.
SELECT
    (FLOOR(temp_avg_c / 2) * 2)::int     AS temp_bin_c,     -- e.g. 24 means 24–26 °C
    COUNT(*)                             AS days,
    ROUND(AVG(consumption_gwh), 1)       AS avg_gwh
FROM v_daily_analysis
WHERE day_type = 'workday'
GROUP BY 1
HAVING COUNT(*) >= 5
ORDER BY 1;


-- name: temperature_correlation
-- Correlation is computed separately for the cold and hot sides, because
-- over the whole range the U shape cancels out and correlation looks weak.
SELECT
    ROUND(CORR(consumption_gwh, temp_avg_c)::numeric, 2)                                    AS corr_all,
    ROUND((CORR(consumption_gwh, temp_avg_c) FILTER (WHERE temp_avg_c < 18))::numeric, 2)  AS corr_below_18c,
    ROUND((CORR(consumption_gwh, temp_avg_c) FILTER (WHERE temp_avg_c > 24))::numeric, 2)  AS corr_above_24c,
    ROUND((REGR_SLOPE(consumption_gwh, temp_avg_c) FILTER (WHERE temp_avg_c > 24))::numeric, 2) AS gwh_per_degree_above_24c,
    ROUND((REGR_SLOPE(consumption_gwh, temp_avg_c) FILTER (WHERE temp_avg_c < 18))::numeric, 2) AS gwh_per_degree_below_18c
FROM v_daily_analysis
WHERE day_type = 'workday';


-- name: daily_points
-- Raw points for the scatter plot (also used by Power BI).
SELECT date_tr, temp_avg_c, consumption_gwh, month
FROM v_daily_analysis
WHERE day_type = 'workday'
ORDER BY date_tr;
