-- =====================================================================
-- 01_create_tables.sql
-- Creates the core tables. Safe to re-run (IF NOT EXISTS).
-- All timestamps are stored in UTC (timestamptz). Convert to
-- Europe/Istanbul only when reading:  ts_utc AT TIME ZONE 'Europe/Istanbul'
-- =====================================================================

-- Hourly actual electricity consumption for Türkiye (source: EPİAŞ)
CREATE TABLE IF NOT EXISTS hourly_consumption (
    ts_utc           timestamptz   PRIMARY KEY,          -- start of the hour
    consumption_mwh  numeric(10,2) NOT NULL CHECK (consumption_mwh >= 0),
    loaded_at        timestamptz   NOT NULL DEFAULT now()
);

-- Cities used for the population-weighted temperature
CREATE TABLE IF NOT EXISTS cities (
    city_name        text          PRIMARY KEY,
    latitude         numeric(7,4)  NOT NULL,
    longitude        numeric(7,4)  NOT NULL,
    population       integer       NOT NULL,
    population_year  smallint      NOT NULL               -- TÜİK ADNKS year
);

-- Hourly temperature per city (source: Open-Meteo)
-- is_forecast = false -> observed (historical), true -> weather forecast
CREATE TABLE IF NOT EXISTS hourly_weather (
    ts_utc           timestamptz   NOT NULL,
    city_name        text          NOT NULL REFERENCES cities(city_name),
    temperature_c    numeric(5,2),
    is_forecast      boolean       NOT NULL DEFAULT false,
    loaded_at        timestamptz   NOT NULL DEFAULT now(),
    PRIMARY KEY (ts_utc, city_name, is_forecast)
);

-- Holiday calendar (dates are local Türkiye dates)
-- holiday_type: 'official'  -> national holidays (e.g. 23 Nisan)
--               'religious' -> Ramazan / Kurban Bayramı days
--               'eve'       -> arife (half day)
CREATE TABLE IF NOT EXISTS holidays (
    holiday_date     date          NOT NULL,
    holiday_name     text          NOT NULL,
    holiday_type     text          NOT NULL
                     CHECK (holiday_type IN ('official', 'religious', 'eve')),
    is_half_day      boolean       NOT NULL DEFAULT false,
    PRIMARY KEY (holiday_date, holiday_name)
);

-- Seed cities: city-centre coordinates, population from TÜİK ADNKS 2025
INSERT INTO cities (city_name, latitude, longitude, population, population_year) VALUES
    ('Istanbul', 41.0082, 28.9784, 15754053, 2025),
    ('Ankara',   39.9334, 32.8597,  5910320, 2025),
    ('Izmir',    38.4237, 27.1428,  4504185, 2025),
    ('Bursa',    40.1885, 29.0610,  3263011, 2025),
    ('Antalya',  36.8969, 30.7133,  2777677, 2025)
ON CONFLICT (city_name) DO NOTHING;
