using Hangfire;
using Microsoft.AspNetCore.Mvc;
using PowerForecast.Application;
using PowerForecast.Domain;

namespace PowerForecast.WebApi.Controllers;

// Dates in query strings are LOCAL Türkiye dates (yyyy-MM-dd). Responses carry both UTC and Türkiye time.

public record ConsumptionDto(DateTime TimestampUtc, DateTime TimestampTr, decimal ConsumptionMwh);
public record ForecastDto(DateTime TimestampUtc, DateTime TimestampTr, decimal PredictedMwh, decimal? LowerMwh, decimal? UpperMwh, string ModelVersion, string Source, DateTime CreatedAt);
public record CompareDto(DateTime TimestampUtc, DateTime TimestampTr, decimal? ActualMwh, decimal PredictedMwh, decimal? ErrorPct, string ModelVersion, string Source);
public record AccuracySummaryDto(int Days, decimal? AverageMape, decimal? AverageMae, IReadOnlyList<DailyAccuracy> Daily);

internal static class Range
{
    public static (DateTime FromUtc, DateTime ToUtcExclusive) Of(DateOnly from, DateOnly to) =>
        (TurkeyTime.StartOfDayUtc(from), TurkeyTime.StartOfDayUtc(to.AddDays(1)));

    public static IActionResult? Validate(DateOnly from, DateOnly to, int maxDays = 400) =>
        to < from ? new BadRequestObjectResult("'to' must be on or after 'from'.")
        : to.DayNumber - from.DayNumber > maxDays ? new BadRequestObjectResult($"Range is limited to {maxDays} days.")
        : null;
}

[ApiController]
[Route("api/consumption")]
public class ConsumptionController(IConsumptionRepository consumption) : ControllerBase
{
    /// <summary>Actual hourly consumption.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct)
    {
        if (Range.Validate(from, to) is { } error) return error;
        var (f, t) = Range.Of(from, to);
        var rows = await consumption.GetRangeAsync(f, t, ct);
        return Ok(rows.Select(r => new ConsumptionDto(r.TimestampUtc, TurkeyTime.ToLocal(r.TimestampUtc), r.ConsumptionMwh)));
    }
}

[ApiController]
[Route("api/forecasts")]
public class ForecastsController(IForecastRepository forecasts, IConsumptionRepository consumption, TimeProvider time) : ControllerBase
{
    /// <summary>Tomorrow's 24-hour forecast (live forecasts made by the daily job).</summary>
    [HttpGet("next-day")]
    public async Task<IActionResult> NextDay(CancellationToken ct)
    {
        var tomorrow = TurkeyTime.Today(time.GetUtcNow()).AddDays(1);
        var (f, t) = Range.Of(tomorrow, tomorrow);
        var rows = await forecasts.GetLatestAsync(f, t, ForecastSource.Live, ct);
        if (rows.Count == 0) return NotFound($"No forecast for {tomorrow} yet. Run POST /api/jobs/daily-run.");
        return Ok(new
        {
            date = tomorrow,
            forecasts = rows.Select(r => new ForecastDto(r.TargetTimestampUtc, TurkeyTime.ToLocal(r.TargetTimestampUtc),
                r.PredictedMwh, r.LowerMwh, r.UpperMwh, r.ModelVersion, r.Source, r.CreatedAt)),
        });
    }

    /// <summary>Forecast and actual side by side. source = live | backfill (default: both, live preferred).</summary>
    [HttpGet("compare")]
    public async Task<IActionResult> Compare([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? source, CancellationToken ct)
    {
        if (Range.Validate(from, to) is { } error) return error;
        if (source is not null && source != ForecastSource.Live && source != ForecastSource.Backfill)
            return BadRequest("source must be 'live' or 'backfill'.");
        var (f, t) = Range.Of(from, to);

        var predicted = source is null
            ? MergePreferLive(await forecasts.GetLatestAsync(f, t, ForecastSource.Live, ct),
                              await forecasts.GetLatestAsync(f, t, ForecastSource.Backfill, ct))
            : await forecasts.GetLatestAsync(f, t, source, ct);
        var actual = (await consumption.GetRangeAsync(f, t, ct)).ToDictionary(a => a.TimestampUtc, a => a.ConsumptionMwh);

        return Ok(predicted.Select(p =>
        {
            decimal? a = actual.TryGetValue(p.TargetTimestampUtc, out var v) ? v : null;
            decimal? err = a is > 0 ? Math.Round((p.PredictedMwh - a.Value) / a.Value * 100m, 2) : null;
            return new CompareDto(p.TargetTimestampUtc, TurkeyTime.ToLocal(p.TargetTimestampUtc), a, p.PredictedMwh, err, p.ModelVersion, p.Source);
        }));
    }

    private static IReadOnlyList<Forecast> MergePreferLive(IReadOnlyList<Forecast> live, IReadOnlyList<Forecast> backfill)
    {
        var byHour = backfill.ToDictionary(x => x.TargetTimestampUtc);
        foreach (var l in live) byHour[l.TargetTimestampUtc] = l;
        return byHour.Values.OrderBy(x => x.TargetTimestampUtc).ToList();
    }
}

[ApiController]
[Route("api/accuracy")]
public class AccuracyController(IAccuracyRepository accuracy) : ControllerBase
{
    /// <summary>Daily MAPE trend and averages.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateOnly from, [FromQuery] DateOnly to, [FromQuery] string? source, CancellationToken ct)
    {
        if (Range.Validate(from, to, maxDays: 800) is { } error) return error;   // daily rows: a longer range is fine
        var rows = (await accuracy.GetRangeAsync(from, to, ct)).Where(r => source is null || r.Source == source).ToList();
        return Ok(new AccuracySummaryDto(
            rows.Count,
            rows.Count > 0 ? Math.Round(rows.Average(r => r.Mape), 3) : null,
            rows.Count > 0 ? Math.Round(rows.Average(r => r.Mae), 1) : null,
            rows));
    }
}

[ApiController]
[Route("api/model-info")]
public class ModelInfoController(IMlClient ml) : ControllerBase
{
    /// <summary>Model version, training date and test metrics, forwarded from the ML service.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        try { return Ok(await ml.GetModelInfoAsync(ct)); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or Polly.CircuitBreaker.BrokenCircuitException)
        {
            return Problem(title: "ML service unavailable", detail: ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}

[ApiController]
[Route("api/jobs")]
public class JobsController(IBackgroundJobClient jobs, IJobRunRepository jobRuns) : ControllerBase
{
    /// <summary>Queue the daily job now (development / demo). Returns the Hangfire job id.</summary>
    [HttpPost("daily-run")]
    public IActionResult DailyRun()
    {
        var id = jobs.Enqueue<DailyForecastJob>(j => j.RunAsync(CancellationToken.None));
        return Accepted(new { hangfireJobId = id, check = "/api/jobs/runs" });
    }

    /// <summary>Create past forecasts (with observed temperature) so the dashboard has history.</summary>
    [HttpPost("backfill")]
    public IActionResult Backfill([FromQuery] DateOnly from, [FromQuery] DateOnly to)
    {
        if (Range.Validate(from, to, maxDays: 800) is { } error) return error;
        var id = jobs.Enqueue<ForecastBackfillJob>(j => j.RunAsync(from, to, CancellationToken.None));
        return Accepted(new { hangfireJobId = id, check = "/api/jobs/runs" });
    }

    /// <summary>Most recent job executions with status and error message.</summary>
    [HttpGet("runs")]
    public async Task<IActionResult> Runs([FromQuery] int count = 20, CancellationToken ct = default) =>
        Ok(await jobRuns.GetRecentAsync(Math.Clamp(count, 1, 200), ct));
}
