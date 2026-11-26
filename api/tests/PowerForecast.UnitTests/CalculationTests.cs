using System.Text.Json;
using PowerForecast.Application;
using PowerForecast.Domain;
using PowerForecast.Infrastructure.Clients;

namespace PowerForecast.UnitTests;

public class TurkeyTimeTests
{
    [Fact]
    public void Local_midnight_is_21_utc_of_previous_day()
    {
        Assert.Equal(new DateTime(2026, 11, 26, 21, 0, 0, DateTimeKind.Utc), TurkeyTime.StartOfDayUtc(new DateOnly(2026, 11, 27)));
    }

    [Fact]
    public void A_local_day_has_24_hours()
    {
        var hours = TurkeyTime.HoursOfDayUtc(new DateOnly(2026, 3, 29)); // last Sunday of March: no DST in Türkiye since 2016
        Assert.Equal(24, hours.Count);
        Assert.Equal(new DateTime(2026, 3, 28, 21, 0, 0, DateTimeKind.Utc), hours[0]);
    }

    [Fact]
    public void Today_uses_turkey_date_not_utc_date()
    {
        // 22:30 UTC on 26 Nov is already 01:30 on 27 Nov in Türkiye
        Assert.Equal(new DateOnly(2026, 11, 27), TurkeyTime.Today(new DateTimeOffset(2026, 11, 26, 22, 30, 0, TimeSpan.Zero)));
    }
}

public class WeightedTemperatureTests
{
    private static readonly List<City> Cities =
    [
        new() { Name = "A", Population = 3_000_000 },
        new() { Name = "B", Population = 1_000_000 },
    ];

    [Fact]
    public void Weights_by_population()
    {
        var hour = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var weather = new List<HourlyWeather>
        {
            new() { TimestampUtc = hour, CityName = "A", TemperatureC = 10m },
            new() { TimestampUtc = hour, CityName = "B", TemperatureC = 30m },
        };
        // (10 * 3 + 30 * 1) / 4 = 15
        Assert.Equal([15.0], WeightedTemperature.ForHours([hour], weather, Cities));
    }

    [Fact]
    public void Missing_city_value_throws_instead_of_silently_averaging_fewer_cities()
    {
        var hour = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var weather = new List<HourlyWeather> { new() { TimestampUtc = hour, CityName = "A", TemperatureC = 10m } };
        Assert.Throws<InvalidOperationException>(() => WeightedTemperature.ForHours([hour], weather, Cities));
    }
}

public class AccuracyTests
{
    [Fact]
    public void Computes_mape_and_mae_on_matching_hours_only()
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var actual = new List<HourlyConsumption>
        {
            new() { TimestampUtc = t0, ConsumptionMwh = 100 },
            new() { TimestampUtc = t0.AddHours(1), ConsumptionMwh = 200 },
        };
        var predicted = new List<Forecast>
        {
            new() { TargetTimestampUtc = t0, PredictedMwh = 110 },              // 10 %
            new() { TargetTimestampUtc = t0.AddHours(1), PredictedMwh = 180 },  // 10 %
            new() { TargetTimestampUtc = t0.AddHours(2), PredictedMwh = 999 },  // no actual -> ignored
        };
        var result = Accuracy.Compute(actual, predicted)!;
        Assert.Equal(10m, result.Mape);
        Assert.Equal(15m, result.Mae);
        Assert.Equal(2, result.Hours);
    }

    [Fact]
    public void Returns_null_when_nothing_matches()
    {
        Assert.Null(Accuracy.Compute([], [new Forecast { TargetTimestampUtc = DateTime.UtcNow, PredictedMwh = 1 }]));
    }
}

public class OpenMeteoParseTests
{
    private static readonly List<City> TwoCities = [new() { Name = "Istanbul" }, new() { Name = "Ankara" }];

    private const string Location = """
        {"hourly":{"time":["2026-11-27T00:00","2026-11-27T01:00"],"temperature_2m":[8.5,null]}}
        """;

    [Fact]
    public void Parses_array_for_several_cities_and_skips_nulls()
    {
        using var doc = JsonDocument.Parse($"[{Location},{Location}]");
        var rows = OpenMeteoClient.Parse(doc.RootElement, TwoCities, isForecast: true);
        Assert.Equal(2, rows.Count);                       // one non-null value per city
        Assert.All(rows, r => Assert.True(r.IsForecast));
        Assert.Equal(new DateTime(2026, 11, 27, 0, 0, 0, DateTimeKind.Utc), rows[0].TimestampUtc);
        Assert.Equal(DateTimeKind.Utc, rows[0].TimestampUtc.Kind);
        Assert.Equal(["Istanbul", "Ankara"], rows.Select(r => r.CityName));
    }

    [Fact]
    public void Parses_single_object_for_one_city()
    {
        using var doc = JsonDocument.Parse(Location);
        var rows = OpenMeteoClient.Parse(doc.RootElement, [new City { Name = "Izmir" }], isForecast: false);
        Assert.Single(rows);
        Assert.Equal(8.5m, rows[0].TemperatureC);
    }
}
