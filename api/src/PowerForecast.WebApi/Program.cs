using Hangfire;
using Microsoft.EntityFrameworkCore;
using PowerForecast.Application;
using PowerForecast.Domain;
using PowerForecast.Infrastructure;
using PowerForecast.Infrastructure.Persistence;
using PowerForecast.WebApi;

// Secrets and connection settings come from environment variables (.env locally, docker compose in containers)
EnvironmentConfiguration.LoadDotEnv(Directory.GetCurrentDirectory());

var builder = WebApplication.CreateBuilder(args);
EnvironmentConfiguration.MapEnvironmentVariables(builder.Configuration);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

// Create / update the tables owned by the backend (forecasts, daily_accuracy, job_runs)
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();                     // /openapi/v1.json
    app.UseHangfireDashboard("/hangfire"); // development only (CLAUDE.md 7.3)
}

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// Daily job: every day at the configured time, Türkiye time (default 14:00, "bugün öğleden sonra")
app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<DailyForecastJob>(
    DailyForecastJob.Name,
    job => job.RunAsync(CancellationToken.None),
    app.Configuration["Jobs:DailyCron"] ?? "0 14 * * *",
    new RecurringJobOptions { TimeZone = TurkeyTime.Zone });

app.Run();
