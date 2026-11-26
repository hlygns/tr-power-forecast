using System.Globalization;
using System.Text.Json;
using PowerForecast.Application;
using PowerForecast.Domain;

namespace PowerForecast.Infrastructure.Clients;

public class OpenMeteoOptions
{
    public string ForecastUrl { get; set; } = "https://api.open-meteo.com/v1/forecast";
    public string ArchiveUrl { get; set; } = "https://archive-api.open-meteo.com/v1/archive";
}

/// <summary>Open-Meteo (free, no API key). Parameters verified with live requests.</summary>
public class OpenMeteoClient(HttpClient http, Microsoft.Extensions.Options.IOptions<OpenMeteoOptions> options) : IWeatherClient
{
    public Task<IReadOnlyList<HourlyWeather>> GetForecastAsync(IReadOnlyList<City> cities, DateOnly fromUtc, DateOnly toUtc, CancellationToken ct) =>
        FetchAsync(options.Value.ForecastUrl, cities, fromUtc, toUtc, isForecast: true, ct);

    public Task<IReadOnlyList<HourlyWeather>> GetObservedAsync(IReadOnlyList<City> cities, DateOnly fromUtc, DateOnly toUtc, CancellationToken ct) =>
        FetchAsync(options.Value.ArchiveUrl, cities, fromUtc, toUtc, isForecast: false, ct);

    private async Task<IReadOnlyList<HourlyWeather>> FetchAsync(
        string baseUrl, IReadOnlyList<City> cities, DateOnly fromUtc, DateOnly toUtc, bool isForecast, CancellationToken ct)
    {
        // InvariantCulture: on a Turkish system 41.0082 would otherwise become "41,0082"
        string Join(IEnumerable<decimal> values) => string.Join(",", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));
        var url = $"{baseUrl}?latitude={Join(cities.Select(c => c.Latitude))}" +
                  $"&longitude={Join(cities.Select(c => c.Longitude))}" +
                  $"&hourly=temperature_2m&timezone=UTC" +
                  $"&start_date={fromUtc:yyyy-MM-dd}&end_date={toUtc:yyyy-MM-dd}";

        using var response = await http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return Parse(doc.RootElement, cities, isForecast);
    }

    /// <summary>Several locations -> JSON array (same order as requested); one location -> a single object.</summary>
    public static IReadOnlyList<HourlyWeather> Parse(JsonElement root, IReadOnlyList<City> cities, bool isForecast)
    {
        var locations = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToList() : [root];
        if (locations.Count != cities.Count)
            throw new InvalidOperationException($"Open-Meteo returned {locations.Count} locations for {cities.Count} cities.");

        var rows = new List<HourlyWeather>();
        for (var i = 0; i < cities.Count; i++)
        {
            var hourly = locations[i].GetProperty("hourly");
            var times = hourly.GetProperty("time").EnumerateArray().ToList();
            var temps = hourly.GetProperty("temperature_2m").EnumerateArray().ToList();
            for (var j = 0; j < times.Count; j++)
            {
                if (temps[j].ValueKind != JsonValueKind.Number) continue; // archive lags: recent hours are null
                var ts = DateTime.ParseExact(times[j].GetString()!, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                rows.Add(new HourlyWeather
                {
                    TimestampUtc = DateTime.SpecifyKind(ts, DateTimeKind.Utc),
                    CityName = cities[i].Name,
                    TemperatureC = temps[j].GetDecimal(),
                    IsForecast = isForecast,
                });
            }
        }
        return rows;
    }
}
