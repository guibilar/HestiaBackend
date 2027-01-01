namespace Hestia.Modules.Calendar.Application;

/// <summary>The settings of the Calendar module (section <c>Calendar</c>).</summary>
public sealed class CalendarOptions
{
    public const string SectionName = "Calendar";

    /// <summary>How long the Calendar waits for the source of one module. After it, that module is "Failed".</summary>
    public TimeSpan SourceTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The iCalendar feed for calendar apps (<c>GET /api/calendar/feed.ics</c>).</summary>
    public CalendarFeedOptions Feed { get; set; } = new();

    /// <summary>True when the settings can work. The host checks this at start.</summary>
    public bool IsValid() => SourceTimeout > TimeSpan.Zero && Feed.IsValid();

    public const string ValidationMessage =
        "Calendar: set SourceTimeout above zero. " +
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
