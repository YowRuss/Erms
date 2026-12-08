using Microsoft.Extensions.Options;

namespace Erms.Infrastructure;

/// <summary>Stores UTC; business dates ("today", filing dates) use the configured local zone.</summary>
public interface IAppClock
{
    DateTime UtcNow { get; }
    DateTime LocalNow { get; }
    DateOnly Today { get; }
    TimeZoneInfo TimeZone { get; }
    DateTime ToLocal(DateTime utc);
}

public sealed class AppClock : IAppClock
{
    private readonly TimeProvider _time;

    public AppClock(TimeProvider time, IOptions<AppOptions> options)
    {
        _time = time;
        TimeZone = ResolveZone(options.Value.TimeZone);
    }

    public TimeZoneInfo TimeZone { get; }

    public DateTime UtcNow => _time.GetUtcNow().UtcDateTime;

    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(UtcNow, TimeZone);

    public DateOnly Today => DateOnly.FromDateTime(LocalNow);

    public DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

    private static TimeZoneInfo ResolveZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            // The Philippines has no DST, so a fixed +08:00 zone is exact.
            return TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(8), "Philippine Time", "Philippine Time");
        }
    }
}
