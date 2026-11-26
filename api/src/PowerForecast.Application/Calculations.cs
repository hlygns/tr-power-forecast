using PowerForecast.Domain;

namespace PowerForecast.Application;

public static class WeightedTemperature
{
    /// <summary>
    /// Population-weighted national temperature for each requested UTC hour
    /// (same rule as the SQL view v_weighted_temperature: every city must have a value).
    /// </summary>
    public static IReadOnlyList<double> ForHours(IReadOnlyList<DateTime> hoursUtc, IReadOnlyList<HourlyWeather> weather, IReadOnlyList<City> cities)
    {
        if (cities.Count == 0) throw new InvalidOperationException("No cities configured.");
        var byKey = weather
            .Where(w => w.TemperatureC.HasValue)
            .ToDictionary(w => (w.TimestampUtc, w.CityName), w => (double)w.TemperatureC!.Value);
        double totalPopulation = cities.Sum(c => (double)c.Population);

        var result = new List<double>(hoursUtc.Count);
        foreach (var hour in hoursUtc)
        {
            double sum = 0;
            foreach (var city in cities)
            {
                if (!byKey.TryGetValue((hour, city.Name), out var temp))
                    throw new InvalidOperationException($"Missing temperature for {city.Name} at {hour:yyyy-MM-dd HH:mm} UTC.");
                sum += temp * city.Population;
            }
            result.Add(Math.Round(sum / totalPopulation, 2));
        }
        return result;
    }
}

public record AccuracyResult(decimal Mape, decimal Mae, int Hours);

public static class Accuracy
{
    /// <summary>MAPE (%) and MAE (MWh) over the hours that have both an actual and a predicted value.</summary>
    public static AccuracyResult? Compute(IReadOnlyList<HourlyConsumption> actual, IReadOnlyList<Forecast> predicted)
    {
        var actualByHour = actual.ToDictionary(a => a.TimestampUtc, a => a.ConsumptionMwh);
        var pairs = predicted
            .Where(p => actualByHour.TryGetValue(p.TargetTimestampUtc, out var a) && a > 0)
            .Select(p => (Actual: actualByHour[p.TargetTimestampUtc], Predicted: p.PredictedMwh))
            .ToList();
        if (pairs.Count == 0) return null;

        var mape = pairs.Average(x => Math.Abs(x.Actual - x.Predicted) / x.Actual) * 100m;
        var mae = pairs.Average(x => Math.Abs(x.Actual - x.Predicted));
        return new AccuracyResult(Math.Round(mape, 3), Math.Round(mae, 1), pairs.Count);
    }
}
