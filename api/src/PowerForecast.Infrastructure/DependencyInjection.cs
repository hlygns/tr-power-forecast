using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PowerForecast.Application;
using PowerForecast.Infrastructure.Clients;
using PowerForecast.Infrastructure.Persistence;

namespace PowerForecast.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var connectionString = config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.");

        services.AddSingleton(TimeProvider.System);

        // ---- database
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        services.AddScoped<IConsumptionRepository, ConsumptionRepository>();
        services.AddScoped<IWeatherRepository, WeatherRepository>();
        services.AddScoped<ICityRepository, CityRepository>();
        services.AddScoped<IForecastRepository, ForecastRepository>();
        services.AddScoped<IAccuracyRepository, AccuracyRepository>();
        services.AddScoped<IJobRunRepository, JobRunRepository>();

        // ---- external services: IHttpClientFactory + standard resilience
        //      (retries with backoff on transient errors, timeouts, circuit breaker)
        services.Configure<EpiasOptions>(config.GetSection("Epias"));
        services.Configure<OpenMeteoOptions>(config.GetSection("OpenMeteo"));
        services.Configure<MlServiceOptions>(config.GetSection("MlService"));

        services.AddSingleton<EpiasTokenProvider>();
        services.AddHttpClient(EpiasTokenProvider.HttpClientName).AddStandardResilienceHandler();
        services.AddHttpClient<IEpiasClient, EpiasClient>(c =>
            c.BaseAddress = new Uri(config["Epias:BaseUrl"] ?? new EpiasOptions().BaseUrl))
            .AddStandardResilienceHandler();
        services.AddHttpClient<IWeatherClient, OpenMeteoClient>().AddStandardResilienceHandler();
        services.AddHttpClient<IMlClient, MlClient>(c =>
            c.BaseAddress = new Uri((config["MlService:BaseUrl"] ?? new MlServiceOptions().BaseUrl).TrimEnd('/') + "/"))
            .AddStandardResilienceHandler();

        // ---- application services and jobs
        services.AddScoped<ForecastService>();
        services.AddScoped<DailyForecastJob>();
        services.AddScoped<ForecastBackfillJob>();

        // ---- Hangfire (stores its queue in the same PostgreSQL, schema "hangfire")
        services.AddHangfire(h => h
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(connectionString))
            // a failed job is retried 3 times (with Hangfire's increasing delay), then stays "Failed"
            .UseFilter(new AutomaticRetryAttribute { Attempts = 3 }));
        services.AddHangfireServer();

        return services;
    }
}
