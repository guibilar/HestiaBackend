using System.Globalization;
using System.Text;
using Hestia.Modules.Calendar.Contracts;
using Hestia.Platform.Hosting;

namespace Hestia.Modules.Calendar.Application;

/// <summary>
/// The Calendar as an iCalendar feed (<c>GET /api/calendar/feed.ics</c>): the items of all modules from
/// <see cref="CalendarFeedOptions.PastDays"/> before today to <see cref="CalendarFeedOptions.FutureDays"/> after it, for
/// a phone or desktop calendar app that subscribes to it. The app reads it with the feed token
/// (<c>Identity:FeedToken</c>).
/// </summary>
/// <remarks>
/// Each item is one VEVENT. Its UID is the item id, so an app updates an item in place at the next read. A task that is
/// done is left out. The items have no amounts, so the feed has none either.
/// </remarks>
public sealed class CalendarFeed(CalendarAgenda agenda, HestiaDays days, Microsoft.Extensions.Options.IOptions<CalendarOptions> options)
{
    public const string ContentType = "text/calendar; charset=utf-8";

    public async Task<string> GetAsync(CancellationToken cancellationToken)
    {
        var feed = options.Value.Feed;
        var today = days.Today;
        var calendar = await agenda.GetAsync(today.AddDays(-feed.PastDays), today.AddDays(feed.FutureDays), cancellationToken);
        return Write(calendar.Items, feed.Name, days.Now);
    }

    /// <summary>The iCalendar text of the items (RFC 5545): CRLF line ends, lines folded at 75 bytes.</summary>
    public static string Write(IEnumerable<CalendarItem> items, string name, DateTimeOffset now)
    {
        var text = new StringBuilder();
        void Line(string line) => Fold(text, line);

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Hestia//Calendar feed//EN");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line($"X-WR-CALNAME:{Escape(name)}");
        // How often an app reads it again (not every app follows it).
        Line("REFRESH-INTERVAL;VALUE=DURATION:PT1H");
        Line("X-PUBLISHED-TTL:PT1H");
        var stamp = Utc(now);
        foreach (var item in items.Where(i => i.Done != true))
        {
            Line("BEGIN:VEVENT");
            Line($"UID:{Escape(item.Id)}@hestia");
            Line($"DTSTAMP:{stamp}");
            if (item.AllDay || item.StartsAt is null)
            {
                Line($"DTSTART;VALUE=DATE:{Date(item.StartDate)}");
                // DTEND of a whole day is the next day (not included).
                Line($"DTEND;VALUE=DATE:{Date((item.EndDate < item.StartDate ? item.StartDate : item.EndDate).AddDays(1))}");
            }
            else
            {
                Line($"DTSTART:{Utc(item.StartsAt.Value)}");
                Line($"DTEND:{Utc(item.EndsAt is { } end && end >= item.StartsAt.Value ? end : item.StartsAt.Value)}");
            }
            Line($"SUMMARY:{Escape(item.Title)}");
            if (!string.IsNullOrWhiteSpace(item.Text))
            {
                Line($"DESCRIPTION:{Escape(item.Text)}");
            }
            Line($"CATEGORIES:{Escape(item.Module)}");
            Line("TRANSP:TRANSPARENT");
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return text.ToString();
    }

    private static string Date(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Utc(DateTimeOffset moment) => moment.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A TEXT value: backslash, semicolon, comma, and line ends escaped; other control characters out.</summary>
    public static string Escape(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value.Replace("\r\n", "\n", StringComparison.Ordinal))
        {
            switch (c)
            {
                case '\\': text.Append(@"\\"); break;
                case ';': text.Append(@"\;"); break;
                case ',': text.Append(@"\,"); break;
                case '\n': text.Append(@"\n"); break;
                case < ' ' or '\x7f': break;
                default: text.Append(c); break;
            }
        }
        return text.ToString();
    }

    /// <summary>Adds the line, folded so that no line is longer than 75 bytes (UTF-8), never inside a character.</summary>
    private static void Fold(StringBuilder text, string line)
    {
        var bytes = 0;
        var limit = 75;
        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            if (bytes + size > limit)
            {
                text.Append("\r\n ");
                bytes = 0;
                // A folded line starts with a space, which counts.
                limit = 74;
            }
            text.Append(rune.ToString());
            bytes += size;
        }
        text.Append("\r\n");
    }
}
