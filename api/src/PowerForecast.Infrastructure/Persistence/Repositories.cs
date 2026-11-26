using Microsoft.EntityFrameworkCore;
using PowerForecast.Application;
using PowerForecast.Domain;

namespace PowerForecast.Infrastructure.Persistence;

// Upserts load the existing rows of the affected key range once, then update or insert.
// Volumes per call are small (a few days of hourly data), so this stays simple and portable.

public class ConsumptionRepository(AppDbContext db, TimeProvider time) : IConsumptionRepository
{
    public async Task<DateTime?> GetLatestTimestampAsync(CancellationToken ct) =>
        await db.HourlyConsumption.MaxAsync(x => (DateTime?)x.TimestampUtc, ct);

    public async Task<IReadOnlyList<HourlyConsumption>> GetRangeAsync(DateTime fromUtc, DateTime toUtcExclusive, CancellationToken ct) =>
        await db.HourlyConsumption.AsNoTracking()
            .Where(x => x.TimestampUtc >= fromUtc && x.TimestampUtc < toUtcExclusive)
            .OrderBy(x => x.TimestampUtc).ToListAsync(ct);

    public async Task<int> UpsertAsync(IReadOnlyList<HourlyConsumption> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return 0;
        var min = rows.Min(r => r.TimestampUtc);
        var max = rows.Max(r => r.TimestampUtc);
        var existing = await db.HourlyConsumption
            .Where(x => x.TimestampUtc >= min && x.TimestampUtc <= max)
            .ToDictionaryAsync(x => x.TimestampUtc, ct);
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var row in rows)
        {
            if (existing.TryGetValue(row.TimestampUtc, out var current))
            {
                current.ConsumptionMwh = row.ConsumptionMwh;
                current.LoadedAt = now;
            }
            else
            {
                db.HourlyConsumption.Add(new HourlyConsumption { TimestampUtc = row.TimestampUtc, ConsumptionMwh = row.ConsumptionMwh, LoadedAt = now });
            }
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}

public class WeatherRepository(AppDbContext db, TimeProvider time) : IWeatherRepository
{
    public async Task<IReadOnlyList<HourlyWeather>> GetRangeAsync(DateTime fromUtc, DateTime toUtcExclusive, bool isForecast, CancellationToken ct) =>
        await db.HourlyWeather.AsNoTracking()
            .Where(x => x.TimestampUtc >= fromUtc && x.TimestampUtc < toUtcExclusive && x.IsForecast == isForecast)
            .ToListAsync(ct);

    public async Task<int> UpsertAsync(IReadOnlyList<HourlyWeather> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return 0;
        var min = rows.Min(r => r.TimestampUtc);
        var max = rows.Max(r => r.TimestampUtc);
        var existing = await db.HourlyWeather
            .Where(x => x.TimestampUtc >= min && x.TimestampUtc <= max)
            .ToDictionaryAsync(x => (x.TimestampUtc, x.CityName, x.IsForecast), ct);
        var now = time.GetUtcNow().UtcDateTime;
        foreach (var row in rows)
        {
            if (existing.TryGetValue((row.TimestampUtc, row.CityName, row.IsForecast), out var current))
            {
                current.TemperatureC = row.TemperatureC;
                current.LoadedAt = now;
            }
            else
            {
                db.HourlyWeather.Add(new HourlyWeather
                {
                    TimestampUtc = row.TimestampUtc, CityName = row.CityName, TemperatureC = row.TemperatureC,
                    IsForecast = row.IsForecast, LoadedAt = now,
                });
            }
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }
}

public class CityRepository(AppDbContext db) : ICityRepository
{
    public async Task<IReadOnlyList<City>> GetAllAsync(CancellationToken ct) =>
        await db.Cities.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
}

public class ForecastRepository(AppDbContext db) : IForecastRepository
{
    public async Task<int> UpsertAsync(IReadOnlyList<Forecast> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return 0;
        var min = rows.Min(r => r.TargetTimestampUtc);
        var max = rows.Max(r => r.TargetTimestampUtc);
        var existing = await db.Forecasts
            .Where(x => x.TargetTimestampUtc >= min && x.TargetTimestampUtc <= max)
            .ToDictionaryAsync(x => (x.TargetTimestampUtc, x.ModelVersion, x.Source), ct);
        foreach (var row in rows)
        {
            if (existing.TryGetValue((row.TargetTimestampUtc, row.ModelVersion, row.Source), out var current))
            {
                current.PredictedMwh = row.PredictedMwh;
                current.LowerMwh = row.LowerMwh;
                current.UpperMwh = row.UpperMwh;
                current.CreatedAt = row.CreatedAt;
            }
            else
            {
                db.Forecasts.Add(row);
            }
        }
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    public async Task<IReadOnlyList<Forecast>> GetLatestAsync(DateTime fromUtc, DateTime toUtcExclusive, string? source, CancellationToken ct)
    {
        var query = db.Forecasts.AsNoTracking()
            .Where(x => x.TargetTimestampUtc >= fromUtc && x.TargetTimestampUtc < toUtcExclusive);
        if (source is not null) query = query.Where(x => x.Source == source);
        var rows = await query.ToListAsync(ct);
        return rows
            .GroupBy(x => x.TargetTimestampUtc)
            .Select(g => g.OrderByDescending(x => x.CreatedAt).First())
            .OrderBy(x => x.TargetTimestampUtc)
            .ToList();
    }
}

public class AccuracyRepository(AppDbContext db) : IAccuracyRepository
{
    public async Task UpsertAsync(DailyAccuracy row, CancellationToken ct)
    {
        var current = await db.DailyAccuracy.FindAsync([row.Date, row.ModelVersion, row.Source], ct);
        if (current is null) db.DailyAccuracy.Add(row);
        else
        {
            current.Mape = row.Mape;
            current.Mae = row.Mae;
            current.Hours = row.Hours;
            current.ComputedAt = row.ComputedAt;
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DailyAccuracy>> GetRangeAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.DailyAccuracy.AsNoTracking()
            .Where(x => x.Date >= from && x.Date <= to)
            .OrderBy(x => x.Date).ThenBy(x => x.Source).ToListAsync(ct);
}

public class JobRunRepository(AppDbContext db, TimeProvider time) : IJobRunRepository
{
    public async Task<JobRun> StartAsync(string jobName, CancellationToken ct)
    {
        var run = new JobRun { JobName = jobName, StartedAt = time.GetUtcNow().UtcDateTime, Status = JobStatus.Running };
        db.JobRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return run;
    }

    public async Task FinishAsync(JobRun run, string status, string? errorMessage, string? details, CancellationToken ct)
    {
        // If the job failed while saving, half-written entities are still tracked and would make
        // this SaveChanges fail too. Drop them so the failure itself is always recorded.
        db.ChangeTracker.Clear();
        var tracked = await db.JobRuns.FindAsync([run.Id], ct) ?? run;
        tracked.Status = status;
        tracked.ErrorMessage = errorMessage;
        tracked.Details = details;
        tracked.FinishedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<JobRun>> GetRecentAsync(int count, CancellationToken ct) =>
        await db.JobRuns.AsNoTracking().OrderByDescending(x => x.StartedAt).Take(count).ToListAsync(ct);
}
