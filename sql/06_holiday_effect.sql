-- =====================================================================
-- 06_holiday_effect.sql
-- Question: How much does consumption drop on holidays?
-- Method: compare each holiday with "normal" days of the SAME weekday
-- within ±3 weeks. Same weekday matters: a Monday holiday must be
-- compared with normal Mondays, not with Sundays.
-- =====================================================================

-- name: holiday_vs_baseline
WITH holiday_days AS (
    SELECT date_tr, iso_dow, day_type, holiday_name, consumption_gwh
    FROM v_daily_analysis
    WHERE day_type IN ('religious_holiday', 'official_holiday', 'eve')
),
baseline AS (
    SELECT
        h.date_tr,
        AVG(n.consumption_gwh) AS baseline_gwh
    FROM holiday_days h
    JOIN v_daily_analysis n
      ON n.iso_dow = h.iso_dow
     AND n.date_tr BETWEEN h.date_tr - 21 AND h.date_tr + 21
     AND n.day_type IN ('workday', 'weekend')          -- only normal days
    GROUP BY h.date_tr
)
SELECT
    h.date_tr,
    h.day_type,
    h.holiday_name,
    h.consumption_gwh,
    ROUND(b.baseline_gwh, 1)                              AS baseline_gwh,
    ROUND(100 * (h.consumption_gwh / b.baseline_gwh - 1), 1) AS diff_pct
FROM holiday_days h
JOIN baseline b USING (date_tr)
ORDER BY h.date_tr;


-- name: holiday_effect_by_type
-- Average drop per holiday type (holidays falling on workdays only, so the
-- comparison is "lost workday" vs normal workday).
WITH holiday_days AS (
    SELECT date_tr, iso_dow, day_type, consumption_gwh
    FROM v_daily_analysis
    WHERE day_type IN ('religious_holiday', 'official_holiday', 'eve')
      AND iso_dow <= 5
),
compared AS (
    SELECT
        h.day_type,
        h.consumption_gwh / AVG(n.consumption_gwh) - 1 AS diff
    FROM holiday_days h
    JOIN v_daily_analysis n
      ON n.iso_dow = h.iso_dow
     AND n.date_tr BETWEEN h.date_tr - 21 AND h.date_tr + 21
     AND n.day_type = 'workday'
    GROUP BY h.date_tr, h.day_type, h.consumption_gwh
)
SELECT
    day_type,
    COUNT(*)                     AS days,
    ROUND(100 * AVG(diff), 1)    AS avg_diff_pct,
    ROUND(100 * MIN(diff), 1)    AS max_drop_pct
FROM compared
GROUP BY day_type
ORDER BY avg_diff_pct;


-- name: bayram_periods
-- Each religious bayram as a whole period: average drop over its days.
WITH r AS (
    SELECT
        date_tr, year, holiday_name, iso_dow, consumption_gwh,
        CASE WHEN holiday_name LIKE 'Ramazan%' THEN 'Ramazan Bayramı' ELSE 'Kurban Bayramı' END AS bayram
    FROM v_daily_analysis
    WHERE day_type = 'religious_holiday'
),
compared AS (
    SELECT
        r.year, r.bayram, r.date_tr,
        r.consumption_gwh / AVG(n.consumption_gwh) - 1 AS diff
    FROM r
    JOIN v_daily_analysis n
      ON n.iso_dow = r.iso_dow
     AND n.date_tr BETWEEN r.date_tr - 21 AND r.date_tr + 21
     AND n.day_type IN ('workday', 'weekend')
    GROUP BY r.year, r.bayram, r.date_tr, r.consumption_gwh
)
SELECT
    year,
    bayram,
    MIN(date_tr)                AS first_day,
    COUNT(*)                    AS days,
    ROUND(100 * AVG(diff), 1)   AS avg_diff_pct
FROM compared
GROUP BY year, bayram
ORDER BY first_day;
