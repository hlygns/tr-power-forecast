namespace PowerForecast.Domain;

/// <summary>Conversions between UTC (stored) and Türkiye local time (displayed / business dates).</summary>
public static class TurkeyTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public static DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public static DateOnly Today(DateTimeOffset nowUtc) => DateOnly.FromDateTime(ToLocal(nowUtc.UtcDateTime));

    /// <summary>UTC instant of local midnight at the start of the given local date.</summary>
    public static DateTime StartOfDayUtc(DateOnly localDate) =>
        TimeZoneInfo.ConvertTimeToUtc(localDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Zone);

    /// <summary>The 24 (or 23/25 with DST; Türkiye has none since 2016) UTC hour starts of a local date.</summary>
    public static IReadOnlyList<DateTime> HoursOfDayUtc(DateOnly localDate)
    {
        var start = StartOfDayUtc(localDate);
        var end = StartOfDayUtc(localDate.AddDays(1));
        var hours = new List<DateTime>();
        for (var t = start; t < end; t = t.AddHours(1)) hours.Add(t);
        return hours;
    }
}
