using System.Text.Json;
using PowerForecast.Domain;

namespace PowerForecast.Application;

// ---------- External services (implemented in Infrastructure, mocked in tests) ----------

public interface IEpiasClient
{
    /// <summary>Hourly real-time consumption for the given local (Türkiye) dates, inclusive.</summary>
    Task<IReadOnlyList<HourlyConsumption>> GetConsumptionAsync(DateOnly fromLocal, DateOnly toLocal, CancellationToken ct);
}

public interface IWeatherClient
{
    /// <summary>Hourly temperature FORECAST for each city between two UTC dates (inclusive).</summary>
    Task<IReadOnlyList<HourlyWeather>> GetForecastAsync(IReadOnlyList<City> cities, DateOnly fromUtc, DateOnly toUtc, CancellationToken ct);

    /// <summary>Hourly OBSERVED temperature (archive) for each city between two UTC dates (inclusive).</summary>
    Task<IReadOnlyList<HourlyWeather>> GetObservedAsync(IReadOnlyList<City> cities, DateOnly fromUtc, DateOnly toUtc, CancellationToken ct);
}

public record MlHourlyPrediction(int Hour, DateTime TimestampUtc, decimal PredictedMwh);
public record MlPrediction(DateOnly TargetDate, string ModelVersion, IReadOnlyList<MlHourlyPrediction> Predictions);

public interface IMlClient
{
    Task<MlPrediction> PredictAsync(DateOnly targetDate, IReadOnlyList<double> temperatureC, IReadOnlyList<double> historyMwh, CancellationToken ct);
    Task<JsonElement> GetModelInfoAsync(CancellationToken ct);
}

// ---------- Persistence (implemented with EF Core in Infrastructure) ----------

public interface IConsumptionRepository
{
    Task<DateTime?> GetLatestTimestampAsync(CancellationToken ct);
    Task<IReadOnlyList<HourlyConsumption>> GetRangeAsync(DateTime fromUtc, DateTime toUtcExclusive, CancellationToken ct);
    Task<int> UpsertAsync(IReadOnlyList<HourlyConsumption> rows, CancellationToken ct);
}

public interface IWeatherRepository
{
    Task<IReadOnlyList<HourlyWeather>> GetRangeAsync(DateTime fromUtc, DateTime toUtcExclusive, bool isForecast, CancellationToken ct);
    Task<int> UpsertAsync(IReadOnlyList<HourlyWeather> rows, CancellationToken ct);
}

public interface ICityRepository
{
    Task<IReadOnlyList<City>> GetAllAsync(CancellationToken ct);
}

public interface IForecastRepository
{
    Task<int> UpsertAsync(IReadOnlyList<Forecast> rows, CancellationToken ct);
    /// <summary>For each target hour in the range, the most recently created forecast (optionally of one source).</summary>
    Task<IReadOnlyList<Forecast>> GetLatestAsync(DateTime fromUtc, DateTime toUtcExclusive, string? source, CancellationToken ct);
}

public interface IAccuracyRepository
{
    Task UpsertAsync(DailyAccuracy row, CancellationToken ct);
    Task<IReadOnlyList<DailyAccuracy>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct);
}

public interface IJobRunRepository
{
    Task<JobRun> StartAsync(string jobName, CancellationToken ct);
    Task FinishAsync(JobRun run, string status, string? errorMessage, string? details, CancellationToken ct);
    Task<IReadOnlyList<JobRun>> GetRecentAsync(int count, CancellationToken ct);
}
