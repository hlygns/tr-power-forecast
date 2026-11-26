using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PowerForecast.Application;
using PowerForecast.Domain;

namespace PowerForecast.UnitTests;

/// <summary>
/// The daily job is tested without any real service: EPİAŞ, Open-Meteo, the ML service
/// and the database are all replaced by Moq mocks.
/// </summary>
public class DailyForecastJobTests
{
    // "now" = 26 Nov 2026 14:00 in Türkiye (11:00 UTC) -> today 26 Nov, tomorrow 27 Nov
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 11, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Tomorrow = new(2026, 11, 27);
    private static readonly List<City> Cities = [new() { Name = "Istanbul", Population = 1 }];

    private readonly Mock<IEpiasClient> _epias = new();
    private readonly Mock<IWeatherClient> _weather = new();
    private readonly Mock<IMlClient> _ml = new();
    private readonly Mock<IConsumptionRepository> _consumption = new();
    private readonly Mock<IWeatherRepository> _weatherStore = new();
    private readonly Mock<ICityRepository> _cities = new();
    private readonly Mock<IForecastRepository> _forecasts = new();
    private readonly Mock<IAccuracyRepository> _accuracy = new();
    private readonly Mock<IJobRunRepository> _jobRuns = new();
    private readonly Mock<TimeProvider> _time = new();
    private readonly JobRun _run = new() { Id = 1, JobName = DailyForecastJob.Name };

    public DailyForecastJobTests()
    {
        _time.Setup(t => t.GetUtcNow()).Returns(Now);
        _jobRuns.Setup(r => r.StartAsync(DailyForecastJob.Name, It.IsAny<CancellationToken>())).ReturnsAsync(_run);
        _cities.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync(Cities);
        _consumption.Setup(r => r.GetLatestTimestampAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DateTime(2026, 11, 26, 8, 0, 0, DateTimeKind.Utc));
        // default: no stored consumption for any range (specific ranges are set up in HistoryHasHours)
        _consumption.Setup(r => r.GetRangeAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _epias.Setup(e => e.GetConsumptionAsync(It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _forecasts.Setup(f => f.GetLatestAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _weather.Setup(w => w.GetObservedAsync(It.IsAny<IReadOnlyList<City>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        // weather forecast: 10 °C for every hour of tomorrow
        _weather.Setup(w => w.GetForecastAsync(It.IsAny<IReadOnlyList<City>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(TurkeyTime.HoursOfDayUtc(Tomorrow)
                .Select(h => new HourlyWeather { TimestampUtc = h, CityName = "Istanbul", TemperatureC = 10m, IsForecast = true }).ToList());

        // ML returns 24 hours
        _ml.Setup(m => m.PredictAsync(Tomorrow, It.IsAny<IReadOnlyList<double>>(), It.IsAny<IReadOnlyList<double>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MlPrediction(Tomorrow, "v-test",
                TurkeyTime.HoursOfDayUtc(Tomorrow).Select((h, i) => new MlHourlyPrediction(i, h, 40000m)).ToList()));
    }

    private DailyForecastJob CreateJob()
    {
        var service = new ForecastService(_consumption.Object, _forecasts.Object, _accuracy.Object, _ml.Object, _time.Object);
        return new DailyForecastJob(_epias.Object, _weather.Object, _consumption.Object, _weatherStore.Object,
            _cities.Object, _jobRuns.Object, service, _time.Object, NullLogger<DailyForecastJob>.Instance);
    }

    private void HistoryHasHours(int hours) =>
        _consumption.Setup(r => r.GetRangeAsync(
                TurkeyTime.StartOfDayUtc(Tomorrow.AddDays(-8)), TurkeyTime.StartOfDayUtc(Tomorrow.AddDays(-1)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enumerable.Range(0, hours)
                .Select(i => new HourlyConsumption { TimestampUtc = TurkeyTime.StartOfDayUtc(Tomorrow.AddDays(-8)).AddHours(i), ConsumptionMwh = 38000 })
                .ToList());

    [Fact]
    public async Task Happy_path_predicts_tomorrow_and_stores_24_forecasts_with_model_version()
    {
        HistoryHasHours(168);

        await CreateJob().RunAsync(CancellationToken.None);

        // the ML service got 24 temperatures and 168 history values
        _ml.Verify(m => m.PredictAsync(Tomorrow,
            It.Is<IReadOnlyList<double>>(t => t.Count == 24 && t.All(x => x == 10.0)),
            It.Is<IReadOnlyList<double>>(h => h.Count == 168),
            It.IsAny<CancellationToken>()), Times.Once);
        // 24 live forecasts saved with the version returned by the ML service
        _forecasts.Verify(f => f.UpsertAsync(
            It.Is<IReadOnlyList<Forecast>>(rows => rows.Count == 24 && rows.All(r => r.ModelVersion == "v-test" && r.Source == ForecastSource.Live)),
            It.IsAny<CancellationToken>()), Times.Once);
        _jobRuns.Verify(r => r.FinishAsync(_run, JobStatus.Succeeded, null, It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Refetches_epias_from_one_day_before_latest_stored_hour()
    {
        HistoryHasHours(168);
        await CreateJob().RunAsync(CancellationToken.None);
        // latest stored hour = 26 Nov 08:00 UTC (= 11:00 TR) -> fetch 25 Nov .. 26 Nov
        _epias.Verify(e => e.GetConsumptionAsync(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 26), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Missing_history_fails_the_job_records_the_error_and_does_not_call_ml()
    {
        HistoryHasHours(150); // some hours missing

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateJob().RunAsync(CancellationToken.None));

        Assert.Contains("168", ex.Message);
        _ml.Verify(m => m.PredictAsync(It.IsAny<DateOnly>(), It.IsAny<IReadOnlyList<double>>(), It.IsAny<IReadOnlyList<double>>(), It.IsAny<CancellationToken>()), Times.Never);
        _jobRuns.Verify(r => r.FinishAsync(_run, JobStatus.Failed, It.Is<string?>(m => m!.Contains("168")), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Ml_service_down_fails_the_job_so_hangfire_can_retry()
    {
        HistoryHasHours(168);
        _ml.Setup(m => m.PredictAsync(It.IsAny<DateOnly>(), It.IsAny<IReadOnlyList<double>>(), It.IsAny<IReadOnlyList<double>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"));

        await Assert.ThrowsAsync<HttpRequestException>(() => CreateJob().RunAsync(CancellationToken.None));

        _forecasts.Verify(f => f.UpsertAsync(It.IsAny<IReadOnlyList<Forecast>>(), It.IsAny<CancellationToken>()), Times.Never);
        _jobRuns.Verify(r => r.FinishAsync(_run, JobStatus.Failed, "connection refused", It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Observed_weather_failure_does_not_stop_the_forecast()
    {
        HistoryHasHours(168);
        _weather.Setup(w => w.GetObservedAsync(It.IsAny<IReadOnlyList<City>>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("archive down"));

        await CreateJob().RunAsync(CancellationToken.None);

        _forecasts.Verify(f => f.UpsertAsync(It.IsAny<IReadOnlyList<Forecast>>(), It.IsAny<CancellationToken>()), Times.Once);
        _jobRuns.Verify(r => r.FinishAsync(_run, JobStatus.Succeeded, null, It.Is<string?>(d => d!.Contains("failed (ignored)")), It.IsAny<CancellationToken>()), Times.Once);
    }
}
