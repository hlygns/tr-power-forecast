using PowerForecast.Domain;

namespace PowerForecast.Application;

/// <summary>Building blocks shared by the daily job and the backfill job.</summary>
public class ForecastService(
    IConsumptionRepository consumption,
    IForecastRepository forecasts,
    IAccuracyRepository accuracy,
    IMlClient ml,
    TimeProvider time)
{
    public const int HistoryHours = 168;

    /// <summary>
    /// Consumption the ML service needs for target date D: local D-8 00:00 .. D-2 23:00 (168 h).
    /// D-1 is never needed (48-hour rule), which is why the forecast can be made the afternoon before.
    /// </summary>
    public async Task<IReadOnlyList<double>> GetHistoryAsync(DateOnly targetDate, CancellationToken ct)
    {
        var fromUtc = TurkeyTime.StartOfDayUtc(targetDate.AddDays(-8));
        var toUtc = TurkeyTime.StartOfDayUtc(targetDate.AddDays(-1));
        var rows = await consumption.GetRangeAsync(fromUtc, toUtc, ct);
        if (rows.Count != HistoryHours)
            throw new InvalidOperationException(
                $"History for {targetDate} needs {HistoryHours} hours ({targetDate.AddDays(-8)}..{targetDate.AddDays(-2)}), found {rows.Count}.");
        return rows.OrderBy(r => r.TimestampUtc).Select(r => (double)r.ConsumptionMwh).ToList();
    }

    /// <summary>Ask the ML service for target date and store the 24 forecasts.</summary>
    public async Task<MlPrediction> PredictAndSaveAsync(DateOnly targetDate, IReadOnlyList<double> temperatureC, string source, CancellationToken ct)
    {
        var history = await GetHistoryAsync(targetDate, ct);
        var prediction = await ml.PredictAsync(targetDate, temperatureC, history, ct);
        if (prediction.Predictions.Count != 24)
            throw new InvalidOperationException($"ML service returned {prediction.Predictions.Count} hours instead of 24.");

        var createdAt = time.GetUtcNow().UtcDateTime;
        var rows = prediction.Predictions.Select(p => new Forecast
        {
            TargetTimestampUtc = DateTime.SpecifyKind(p.TimestampUtc, DateTimeKind.Utc),
            PredictedMwh = p.PredictedMwh,
            ModelVersion = prediction.ModelVersion,
            Source = source,
            CreatedAt = createdAt,
        }).ToList();
        await forecasts.UpsertAsync(rows, ct);
        return prediction;
    }

    /// <summary>Compare a local day's forecasts with actual consumption and store MAPE / MAE.</summary>
    public async Task<DailyAccuracy?> ComputeAccuracyAsync(DateOnly date, string source, CancellationToken ct)
    {
        var fromUtc = TurkeyTime.StartOfDayUtc(date);
        var toUtc = TurkeyTime.StartOfDayUtc(date.AddDays(1));
        var actual = await consumption.GetRangeAsync(fromUtc, toUtc, ct);
        var predicted = await forecasts.GetLatestAsync(fromUtc, toUtc, source, ct);
        if (actual.Count < 24 || predicted.Count < 24) return null;   // day not complete yet

        var result = Accuracy.Compute(actual, predicted);
        if (result is null) return null;

        var row = new DailyAccuracy
        {
            Date = date,
            // normally one version per day; if a re-run mixed versions, report the dominant one
            ModelVersion = predicted.GroupBy(p => p.ModelVersion).OrderByDescending(g => g.Count()).First().Key,
            Source = source,
            Mape = result.Mape,
            Mae = result.Mae,
            Hours = result.Hours,
            ComputedAt = time.GetUtcNow().UtcDateTime,
        };
        await accuracy.UpsertAsync(row, ct);
        return row;
    }
}
