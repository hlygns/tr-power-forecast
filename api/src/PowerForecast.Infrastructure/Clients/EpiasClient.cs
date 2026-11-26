using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using PowerForecast.Application;
using PowerForecast.Domain;

namespace PowerForecast.Infrastructure.Clients;

public class EpiasOptions
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    // Verified against the EPİAŞ Transparency Platform v2 docs and a live test (see ml-service/src/data/epias_auth.py)
    public string TgtUrl { get; set; } = "https://giris.epias.com.tr/cas/v1/tickets";
    public string BaseUrl { get; set; } = "https://seffaflik.epias.com.tr/electricity-service/";
}

/// <summary>
/// Gets and caches the TGT (Ticket Granting Ticket). A TGT is valid ~2 hours,
/// so we reuse it instead of logging in on every request. Singleton.
/// </summary>
public class EpiasTokenProvider(IHttpClientFactory httpFactory, IOptions<EpiasOptions> options, TimeProvider time)
{
    public const string HttpClientName = "epias-auth";
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(100); // safety margin below 2 h
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string> GetTokenAsync(CancellationToken ct)
    {
        await _lock.WaitAsync(ct);
        try
        {
            if (_token is not null && time.GetUtcNow() < _expiresAt) return _token;

            var opt = options.Value;
            if (string.IsNullOrWhiteSpace(opt.Username) || string.IsNullOrWhiteSpace(opt.Password))
                throw new InvalidOperationException("EPİAŞ credentials missing (EPIAS_USERNAME / EPIAS_PASSWORD).");

            var http = httpFactory.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, opt.TgtUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["username"] = opt.Username,
                    ["password"] = opt.Password,
                }),
            };
            request.Headers.Accept.ParseAdd("text/plain");
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var tgt = (await response.Content.ReadAsStringAsync(ct)).Trim();
            if (!tgt.StartsWith("TGT-", StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected TGT response from EPİAŞ.");

            _token = tgt;
            _expiresAt = time.GetUtcNow() + Lifetime;
            return tgt;
        }
        finally
        {
            _lock.Release();
        }
    }
}

public class EpiasClient(HttpClient http, EpiasTokenProvider tokens) : IEpiasClient
{
    private const int MaxDaysPerRequest = 365; // tested: 1 year works, 2 years returns HTTP 400

    public async Task<IReadOnlyList<HourlyConsumption>> GetConsumptionAsync(DateOnly fromLocal, DateOnly toLocal, CancellationToken ct)
    {
        var token = await tokens.GetTokenAsync(ct);
        var result = new Dictionary<DateTime, HourlyConsumption>();

        for (var chunkStart = fromLocal; chunkStart <= toLocal; chunkStart = chunkStart.AddDays(MaxDaysPerRequest))
        {
            var chunkEnd = chunkStart.AddDays(MaxDaysPerRequest - 1);
            if (chunkEnd > toLocal) chunkEnd = toLocal;

            using var request = new HttpRequestMessage(HttpMethod.Post, "v1/consumption/data/realtime-consumption")
            {
                // EPİAŞ expects Türkiye local time with an explicit +03:00 offset
                Content = JsonContent.Create(new
                {
                    startDate = chunkStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00+03:00",
                    endDate = chunkEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T23:00:00+03:00",
                }),
            };
            request.Headers.Add("TGT", token);
            using var response = await http.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<EpiasConsumptionResponse>(ct);

            foreach (var item in body?.Items ?? [])
            {
                var utc = item.Date.UtcDateTime;
                result[utc] = new HourlyConsumption { TimestampUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc), ConsumptionMwh = item.Consumption };
            }
        }
        return result.Values.OrderBy(x => x.TimestampUtc).ToList();
    }

    private sealed record EpiasConsumptionResponse([property: JsonPropertyName("items")] List<EpiasConsumptionItem>? Items);
    private sealed record EpiasConsumptionItem(
        [property: JsonPropertyName("date")] DateTimeOffset Date,
        [property: JsonPropertyName("consumption")] decimal Consumption);
}
