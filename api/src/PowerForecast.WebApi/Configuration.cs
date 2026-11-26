namespace PowerForecast.WebApi;

/// <summary>
/// Maps the repo's .env variables (shared with the Python side and docker compose)
/// to .NET configuration keys. Secrets are never stored in appsettings.json.
/// </summary>
public static class EnvironmentConfiguration
{
    /// <summary>Local development: load KEY=VALUE lines from the repo-root .env if it exists.
    /// Existing environment variables win (docker compose sets them directly).</summary>
    public static void LoadDotEnv(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, ".env"))) dir = dir.Parent;
        if (dir is null) return;

        foreach (var line in File.ReadAllLines(Path.Combine(dir.FullName, ".env")))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var eq = trimmed.IndexOf('=');
            if (eq <= 0) continue;
            var key = trimmed[..eq].Trim();
            var value = trimmed[(eq + 1)..].Trim().Trim('"');
            if (Environment.GetEnvironmentVariable(key) is null) Environment.SetEnvironmentVariable(key, value);
        }
    }

    public static void MapEnvironmentVariables(ConfigurationManager config)
    {
        string? Env(string name) => Environment.GetEnvironmentVariable(name);
        var values = new Dictionary<string, string?>();

        if (string.IsNullOrEmpty(config.GetConnectionString("Default")) && Env("POSTGRES_USER") is not null)
        {
            values["ConnectionStrings:Default"] =
                $"Host={Env("POSTGRES_HOST") ?? "localhost"};Port={Env("POSTGRES_PORT") ?? "5432"};" +
                $"Database={Env("POSTGRES_DB")};Username={Env("POSTGRES_USER")};Password={Env("POSTGRES_PASSWORD")}";
        }
        if (Env("EPIAS_USERNAME") is { } user) values["Epias:Username"] = user;
        if (Env("EPIAS_PASSWORD") is { } pass) values["Epias:Password"] = pass;
        if (Env("ML_SERVICE_URL") is { } ml) values["MlService:BaseUrl"] = ml;

        config.AddInMemoryCollection(values);
    }
}
