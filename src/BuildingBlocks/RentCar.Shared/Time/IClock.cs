using Microsoft.Extensions.Options;

namespace RentCar.Shared.Time;

/// <summary>Bound from <c>Clock</c>. IANA id; Windows resolves it through ICU.</summary>
public sealed class ClockOptions
{
    public const string SectionName = "Clock";

    public string TimeZone { get; set; } = "Europe/Chisinau";
}

/// <summary>
/// "Now" and the platform's local time zone (Europe/Chisinau by default). Store UTC; convert to local only
/// for business rules that depend on the calendar (weekends, seasons, invoice months, "today").
/// </summary>
public interface IClock
{
    DateTime UtcNow { get; }

    TimeZoneInfo TimeZone { get; }

    /// <summary>Local calendar date.</summary>
    DateOnly Today { get; }

    DateTime ToLocal(DateTime utc);

    DateTime ToUtc(DateTime local);
}

public static class ClockExtensions
{
    /// <summary>Local calendar date of a UTC instant (e.g. 23:30 UTC on 9 July is already 10 July in Chisinau).</summary>
    public static DateOnly LocalDate(this IClock clock, DateTime utc) => DateOnly.FromDateTime(clock.ToLocal(utc));
}

internal sealed class SystemClock : IClock
{
    private readonly TimeProvider _timeProvider;

    public SystemClock(TimeProvider timeProvider, IOptions<ClockOptions> options)
    {
        _timeProvider = timeProvider;
        TimeZone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);
    }

    public DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public TimeZoneInfo TimeZone { get; }

    public DateOnly Today => DateOnly.FromDateTime(ToLocal(UtcNow));

    public DateTime ToLocal(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZone);

    public DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZone);
}
