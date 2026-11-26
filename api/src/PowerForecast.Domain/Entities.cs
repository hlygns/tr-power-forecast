namespace PowerForecast.Domain;

// All timestamps are UTC (DateTime with Kind = Utc). Convert to Türkiye time only for display.

/// <summary>Actual hourly consumption for Türkiye (source: EPİAŞ). Table: hourly_consumption.</summary>
public class HourlyConsumption
{
    public DateTime TimestampUtc { get; set; }   // start of the hour
    public decimal ConsumptionMwh { get; set; }
    public DateTime LoadedAt { get; set; }
}

/// <summary>City used for the population-weighted temperature. Table: cities.</summary>
public class City
{
    public string Name { get; set; } = "";
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public int Population { get; set; }
    public short PopulationYear { get; set; }
}

/// <summary>Hourly temperature per city (source: Open-Meteo). Table: hourly_weather.</summary>
public class HourlyWeather
{
    public DateTime TimestampUtc { get; set; }
    public string CityName { get; set; } = "";
    public decimal? TemperatureC { get; set; }
    public bool IsForecast { get; set; }          // false = observed, true = weather forecast
    public DateTime LoadedAt { get; set; }
}

/// <summary>One forecasted hour. Table: forecasts.</summary>
public class Forecast
{
    public long Id { get; set; }
    public DateTime TargetTimestampUtc { get; set; }
    public decimal PredictedMwh { get; set; }
    public decimal? LowerMwh { get; set; }
    public decimal? UpperMwh { get; set; }
    public string ModelVersion { get; set; } = "";
    public string Source { get; set; } = ForecastSource.Live;
    public DateTime CreatedAt { get; set; }
}

public static class ForecastSource
{
    /// <summary>Made by the daily job with the weather FORECAST (real-life conditions).</summary>
    public const string Live = "live";
    /// <summary>Made afterwards for past days with OBSERVED temperature (to fill the dashboard history).</summary>
    public const string Backfill = "backfill";
}

/// <summary>Forecast error for one local (Türkiye) day. Table: daily_accuracy.</summary>
public class DailyAccuracy
{
    public DateOnly Date { get; set; }
    public string ModelVersion { get; set; } = "";
    public string Source { get; set; } = ForecastSource.Live;
    public decimal Mape { get; set; }   // %
    public decimal Mae { get; set; }    // MWh
    public int Hours { get; set; }
    public DateTime ComputedAt { get; set; }
}

/// <summary>One execution of a background job. Table: job_runs.</summary>
public class JobRun
{
    public long Id { get; set; }
    public string JobName { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string Status { get; set; } = JobStatus.Running;
    public string? ErrorMessage { get; set; }
    public string? Details { get; set; }
}

public static class JobStatus
{
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
}
