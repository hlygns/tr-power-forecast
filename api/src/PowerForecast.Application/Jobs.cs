using Microsoft.Extensions.Logging;
using PowerForecast.Domain;

namespace PowerForecast.Application;

/// <summary>
/// The daily flow (CLAUDE.md section 4). Runs every afternoon (Türkiye time):
///  1. fetch the latest actual consumption from EPİAŞ and store it
///  2. compare yesterday's forecast with the actual values -> MAPE
///  3. fetch tomorrow's weather forecast from Open-Meteo
///  4. ask the ML service for tomorrow's 24 hours
///  5. store the forecast together with the model version
/// Every run is recorded in job_runs (success or the error message).
/// </summary>
public class DailyForecastJob(
    IEpiasClient epias,
    IWeatherClient weather,
    IConsumptionRepository consumption,
    IWeatherRepository weatherStore,
    ICityRepository cities,
    IJobRunRepository jobRuns,
    ForecastService forecastService,
    TimeProvider time,
    ILogger<DailyForecastJob> logger)
{
    public const string Name = "daily-forecast";

    public async Task RunAsync(CancellationToken ct)
    {
        var run = await jobRuns.StartAsync(Name, ct);
        var details = new List<string>();
        try
        {
            var today = TurkeyTime.Today(time.GetUtcNow());
            var tomorrow = today.AddDays(1);

            // 1) actual consumption: re-fetch from one day before the latest stored hour
            //    (recent values can still be revised) up to today
            var latest = await consumption.GetLatestTimestampAsync(ct);
            var fetchFrom = latest is null ? today.AddDays(-8) : DateOnly.FromDateTime(TurkeyTime.ToLocal(latest.Value)).AddDays(-1);
            var actual = await epias.GetConsumptionAsync(fetchFrom, today, ct);
            await consumption.UpsertAsync(actual, ct);
            details.Add($"consumption: {actual.Count} hours ({fetchFrom:yyyy-MM-dd}..{today:yyyy-MM-dd})");

            // 2) yesterday's accuracy (only if the live forecast for yesterday exists)
            var acc = await forecastService.ComputeAccuracyAsync(today.AddDays(-1), ForecastSource.Live, ct);
            details.Add(acc is null ? "accuracy: no live forecast for yesterday" : $"accuracy {acc.Date:yyyy-MM-dd}: MAPE {acc.Mape}%");

            // 3) weather forecast for tomorrow (+ best-effort observed weather for recent days)
            var cityList = await cities.GetAllAsync(ct);
            var hours = TurkeyTime.HoursOfDayUtc(tomorrow);
            var forecastWeather = await weather.GetForecastAsync(
                cityList, DateOnly.FromDateTime(hours[0]), DateOnly.FromDateTime(hours[^1]), ct);
            await weatherStore.UpsertAsync(forecastWeather, ct);
            var temperatures = WeightedTemperature.ForHours(hours, forecastWeather, cityList);
            details.Add($"weather forecast: {forecastWeather.Count} rows");
            await TryStoreObservedWeatherAsync(cityList, today, details, ct);

            // 4 + 5) prediction for tomorrow, stored with the model version
            var prediction = await forecastService.PredictAndSaveAsync(tomorrow, temperatures, ForecastSource.Live, ct);
            details.Add($"forecast {tomorrow:yyyy-MM-dd}: 24 hours, model {prediction.ModelVersion}");

            await jobRuns.FinishAsync(run, JobStatus.Succeeded, null, string.Join(" | ", details), ct);
            logger.LogInformation("Daily job succeeded: {Details}", string.Join(" | ", details));
        }
        catch (Exception ex)
        {
            await jobRuns.FinishAsync(run, JobStatus.Failed, ex.Message, string.Join(" | ", details), CancellationToken.None);
            logger.LogError(ex, "Daily job failed after: {Details}", string.Join(" | ", details));
            throw; // let Hangfire mark the job failed and retry it
        }
    }

    /// <summary>Observed temperature (archive API lags a few days). Failure here must not stop the forecast.</summary>
    private async Task TryStoreObservedWeatherAsync(IReadOnlyList<City> cityList, DateOnly today, List<string> details, CancellationToken ct)
    {
        try
        {
            var observed = await weather.GetObservedAsync(cityList, today.AddDays(-7), today.AddDays(-1), ct);
            await weatherStore.UpsertAsync(observed, ct);
            details.Add($"observed weather: {observed.Count} rows");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Observed weather update failed; continuing.");
            details.Add("observed weather: failed (ignored)");
        }
    }
}

/// <summary>
/// Creates forecasts for PAST days so the dashboard has a history to compare against.
/// Uses OBSERVED temperature (the forecast at that time is not available), so these rows are
/// marked Source = "backfill" and their accuracy is reported separately from live forecasts.
/// </summary>
public class ForecastBackfillJob(
    IWeatherRepository weatherStore,
    ICityRepository cities,
    IJobRunRepository jobRuns,
    ForecastService forecastService,
    ILogger<ForecastBackfillJob> logger)
{
    public const string Name = "forecast-backfill";

    public async Task RunAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from) throw new ArgumentException("'to' must be on or after 'from'.");
        var run = await jobRuns.StartAsync(Name, ct);
        var cityList = await cities.GetAllAsync(ct);
        var done = 0;
        var failures = new List<string>();

        for (var date = from; date <= to; date = date.AddDays(1))
        {
            try
            {
                var hours = TurkeyTime.HoursOfDayUtc(date);
                var observed = await weatherStore.GetRangeAsync(hours[0], hours[^1].AddHours(1), isForecast: false, ct);
                var temperatures = WeightedTemperature.ForHours(hours, observed, cityList);
                await forecastService.PredictAndSaveAsync(date, temperatures, ForecastSource.Backfill, ct);
                await forecastService.ComputeAccuracyAsync(date, ForecastSource.Backfill, ct);
                done++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Backfill failed for {Date}", date);
                failures.Add($"{date:yyyy-MM-dd}: {ex.Message}");
            }
        }

        var details = $"{from:yyyy-MM-dd}..{to:yyyy-MM-dd}: {done} days ok, {failures.Count} failed";
        var status = failures.Count == 0 ? JobStatus.Succeeded : JobStatus.Failed;
        await jobRuns.FinishAsync(run, status, failures.Count == 0 ? null : string.Join("; ", failures.Take(5)), details, ct);
    }
}
