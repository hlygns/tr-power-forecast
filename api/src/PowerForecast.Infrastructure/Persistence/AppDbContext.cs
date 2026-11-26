using Microsoft.EntityFrameworkCore;
using PowerForecast.Domain;

namespace PowerForecast.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<HourlyConsumption> HourlyConsumption => Set<HourlyConsumption>();
    public DbSet<HourlyWeather> HourlyWeather => Set<HourlyWeather>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<Forecast> Forecasts => Set<Forecast>();
    public DbSet<DailyAccuracy> DailyAccuracy => Set<DailyAccuracy>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // ---- Tables created in Faz 1 by sql/01_create_tables.sql (Python loads them).
        //      EF reads/writes them but does NOT manage them with migrations.
        b.Entity<HourlyConsumption>(e =>
        {
            e.ToTable("hourly_consumption", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.TimestampUtc);
            e.Property(x => x.TimestampUtc).HasColumnName("ts_utc");
            e.Property(x => x.ConsumptionMwh).HasColumnName("consumption_mwh").HasPrecision(10, 2);
            e.Property(x => x.LoadedAt).HasColumnName("loaded_at");
        });

        b.Entity<City>(e =>
        {
            e.ToTable("cities", t => t.ExcludeFromMigrations());
            e.HasKey(x => x.Name);
            e.Property(x => x.Name).HasColumnName("city_name");
            e.Property(x => x.Latitude).HasColumnName("latitude").HasPrecision(7, 4);
            e.Property(x => x.Longitude).HasColumnName("longitude").HasPrecision(7, 4);
            e.Property(x => x.Population).HasColumnName("population");
            e.Property(x => x.PopulationYear).HasColumnName("population_year");
        });

        b.Entity<HourlyWeather>(e =>
        {
            e.ToTable("hourly_weather", t => t.ExcludeFromMigrations());
            e.HasKey(x => new { x.TimestampUtc, x.CityName, x.IsForecast });
            e.Property(x => x.TimestampUtc).HasColumnName("ts_utc");
            e.Property(x => x.CityName).HasColumnName("city_name");
            e.Property(x => x.TemperatureC).HasColumnName("temperature_c").HasPrecision(5, 2);
            e.Property(x => x.IsForecast).HasColumnName("is_forecast");
            e.Property(x => x.LoadedAt).HasColumnName("loaded_at");
        });

        // ---- Tables owned by the .NET backend (created by EF Core migrations).
        b.Entity<Forecast>(e =>
        {
            e.ToTable("forecasts");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.TargetTimestampUtc).HasColumnName("target_ts_utc");
            e.Property(x => x.PredictedMwh).HasColumnName("predicted_mwh").HasPrecision(10, 2);
            e.Property(x => x.LowerMwh).HasColumnName("lower_mwh").HasPrecision(10, 2);
            e.Property(x => x.UpperMwh).HasColumnName("upper_mwh").HasPrecision(10, 2);
            e.Property(x => x.ModelVersion).HasColumnName("model_version").HasMaxLength(64);
            e.Property(x => x.Source).HasColumnName("source").HasMaxLength(16);
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            // one forecast per hour, model version and source (re-runs update it)
            e.HasIndex(x => new { x.TargetTimestampUtc, x.ModelVersion, x.Source }).IsUnique();
        });

        b.Entity<DailyAccuracy>(e =>
        {
            e.ToTable("daily_accuracy");
            e.HasKey(x => new { x.Date, x.ModelVersion, x.Source });
            e.Property(x => x.Date).HasColumnName("date");
            e.Property(x => x.ModelVersion).HasColumnName("model_version").HasMaxLength(64);
            e.Property(x => x.Source).HasColumnName("source").HasMaxLength(16);
            e.Property(x => x.Mape).HasColumnName("mape").HasPrecision(8, 3);
            e.Property(x => x.Mae).HasColumnName("mae").HasPrecision(10, 1);
            e.Property(x => x.Hours).HasColumnName("hours");
            e.Property(x => x.ComputedAt).HasColumnName("computed_at");
        });

        b.Entity<JobRun>(e =>
        {
            e.ToTable("job_runs");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.JobName).HasColumnName("job_name").HasMaxLength(64);
            e.Property(x => x.StartedAt).HasColumnName("started_at");
            e.Property(x => x.FinishedAt).HasColumnName("finished_at");
            e.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
            e.Property(x => x.ErrorMessage).HasColumnName("error_message");
            e.Property(x => x.Details).HasColumnName("details");
            e.HasIndex(x => x.StartedAt);
        });
    }
}
