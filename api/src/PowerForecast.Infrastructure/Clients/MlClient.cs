using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PowerForecast.Application;

namespace PowerForecast.Infrastructure.Clients;

public class MlServiceOptions
{
    public string BaseUrl { get; set; } = "http://localhost:8000";
}

/// <summary>Client for the Python FastAPI service (ml-service/app/main.py).</summary>
public class MlClient(HttpClient http) : IMlClient
{
    public async Task<MlPrediction> PredictAsync(DateOnly targetDate, IReadOnlyList<double> temperatureC, IReadOnlyList<double> historyMwh, CancellationToken ct)
    {
        var request = new PredictRequest(targetDate, temperatureC, historyMwh);
        using var response = await http.PostAsJsonAsync("predict", request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"ML service /predict returned {(int)response.StatusCode}: {error}", null, response.StatusCode);
        }
        var body = await response.Content.ReadFromJsonAsync<PredictResponse>(ct)
                   ?? throw new InvalidOperationException("Empty response from ML service.");
        return new MlPrediction(
            body.TargetDate,
            body.ModelVersion,
            body.Predictions.Select(p => new MlHourlyPrediction(p.Hour, p.TsUtc.UtcDateTime, p.PredictedMwh)).ToList());
    }

    public async Task<JsonElement> GetModelInfoAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync("model-info", ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }

    // JSON contract of the FastAPI service (snake_case)
    private sealed record PredictRequest(
        [property: JsonPropertyName("target_date")] DateOnly TargetDate,
        [property: JsonPropertyName("temperature_c")] IReadOnlyList<double> TemperatureC,
        [property: JsonPropertyName("history_mwh")] IReadOnlyList<double> HistoryMwh);

    private sealed record PredictResponse(
        [property: JsonPropertyName("target_date")] DateOnly TargetDate,
        [property: JsonPropertyName("model_version")] string ModelVersion,
        [property: JsonPropertyName("predictions")] List<PredictionItem> Predictions);

    private sealed record PredictionItem(
        [property: JsonPropertyName("hour")] int Hour,
        [property: JsonPropertyName("ts_utc")] DateTimeOffset TsUtc,
        [property: JsonPropertyName("predicted_mwh")] decimal PredictedMwh);
}
