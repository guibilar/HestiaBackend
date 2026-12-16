using Microsoft.Extensions.Options;

namespace Hestia.Modules.Calendar.Application;

/// <summary>The settings of the Calendar module (section <c>Calendar</c>).</summary>
public sealed class CalendarOptions
{
    public const string SectionName = "Calendar";

    /// <summary>
    /// IANA time zone (for example America/Edmonton) of this module. Without a value, the shared Hestia:TimeZone (T85,
    /// Docker: TZ) applies; set it here only to override that.
    /// </summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>How long the Calendar waits for the source of one module. After it, that module is "Failed".</summary>
    public TimeSpan SourceTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The iCalendar feed for calendar apps (<c>GET /api/calendar/feed.ics</c>).</summary>
    public CalendarFeedOptions Feed { get; set; } = new();

    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    /// <summary>True when the settings can work. The host checks this at start.</summary>
    public bool IsValid()
    {
        if (SourceTimeout <= TimeSpan.Zero || !Feed.IsValid())
        {
            return false;
        }
        try
        {
            GetTimeZone();
            return true;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }

    public const string ValidationMessage =
        "Calendar: set Calendar:TimeZone to an IANA time zone (for example America/Edmonton), and SourceTimeout above zero. " +
        "Feed:PastDays and Feed:FutureDays are zero or more, at most 399 days together, and Feed:Name is not empty.";
}

/// <summary>The iCalendar feed (section <c>Calendar:Feed</c>).</summary>
public sealed class CalendarFeedOptions
{
    /// <summary>The days before today in the feed.</summary>
    public int PastDays { get; set; } = 30;

    /// <summary>The days after today in the feed.</summary>
    public int FutureDays { get; set; } = 365;

    /// <summary>The name that a calendar app shows for the feed.</summary>
    public string Name { get; set; } = "Hestia";

    public bool IsValid() =>
        PastDays >= 0 && FutureDays >= 0 && PastDays + FutureDays + 1 <= Contracts.CalendarLimits.MaxRangeDays &&
        !string.IsNullOrWhiteSpace(Name);
}

/// <summary>Which day it is for the Calendar module: the host's clock (<see cref="TimeProvider"/>) in its time zone.</summary>
public sealed class CalendarDays(TimeProvider time, IOptions<CalendarOptions> options)
{
    public DateTimeOffset Now => time.GetUtcNow();

    public TimeZoneInfo TimeZone => options.Value.GetTimeZone();

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, TimeZone).DateTime);
}
