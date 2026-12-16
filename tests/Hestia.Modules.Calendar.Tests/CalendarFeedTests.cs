using System.Net;
using Hestia.Modules.Calendar.Application;
using Hestia.Modules.Calendar.Contracts;

namespace Hestia.Modules.Calendar.Tests;

/// <summary>The Calendar as an iCalendar feed for calendar apps, read with the feed token.</summary>
public class CalendarFeedTests
{
    private const string FeedToken = "a-feed-token-that-is-long-enough-1234";
    private const string Feed = $"{CalendarHost.Calendar}/feed.ics";

    [Fact]
    public async Task TheFeed_HasTheEvents_AsVevents()
    {
        await using var host = CalendarHost.Start();
        var dentist = await host.AddAsync(new CalendarEventRequest("Dentist, cleaning", StartsAt: CalendarHost.Toronto(2026, 10, 20, 9),
            EndsAt: CalendarHost.Toronto(2026, 10, 20, 10), Location: "Main St"));
        await host.AddAsync(new CalendarEventRequest("Trip", AllDay: true, StartDate: new DateOnly(2026, 10, 23), EndDate: new DateOnly(2026, 10, 25)));

        var response = await host.Client.GetAsync(Feed);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/calendar", response.Content.Headers.ContentType?.MediaType);
        var ics = await response.Content.ReadAsStringAsync();
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", ics);
        Assert.EndsWith("END:VCALENDAR\r\n", ics);
        Assert.Contains($"UID:calendar.event.{dentist.Id}@hestia\r\n", ics);
        Assert.Contains("SUMMARY:Dentist\\, cleaning\r\n", ics);
        // 9:00 in Toronto (summer time) is 13:00 UTC.
        Assert.Contains("DTSTART:20261020T130000Z\r\n", ics);
        Assert.Contains("DTEND:20261020T140000Z\r\n", ics);
        // A whole-day event ends on the day after its last day.
        Assert.Contains("DTSTART;VALUE=DATE:20261023\r\nDTEND;VALUE=DATE:20261026\r\n", ics);
    }

    [Fact]
    public async Task TheFeedToken_ReadsTheFeed_AndNothingElse()
    {
        await using var host = CalendarHost.Start(signedIn: false, new Dictionary<string, string?> { ["Identity:FeedToken"] = FeedToken });

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync($"{Feed}?token={FeedToken}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync($"{Feed}?token=wrong-{FeedToken}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(Feed)).StatusCode);
        // Elsewhere the token counts for nothing.
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync($"{CalendarHost.Calendar}?token={FeedToken}")).StatusCode);
    }

    [Fact]
    public async Task WithoutAFeedToken_TheFeedNeedsASignIn()
    {
        await using var host = CalendarHost.Start(signedIn: false);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync($"{Feed}?token=")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync($"{Feed}?token={FeedToken}")).StatusCode);
    }

    [Fact]
    public void TheText_IsEscaped_AndLongLinesAreFolded_AndDoneTasksLeftOut()
    {
        var day = new DateOnly(2026, 10, 20);
        var items = new[]
        {
            CalendarItem.Day("tasks.task-due.1", "Tasks", "task-due", "Line one\nmore; a\\b, c", null, day, null, done: false),
            CalendarItem.Day("tasks.task-due.2", "Tasks", "task-due", "Done already", null, day, null, done: true),
            CalendarItem.Day("people.birthday.3", "People", "birthday", new string('é', 60), "Turns 40", day, null)
        };

        var ics = CalendarFeed.Write(items, "Hestia", new DateTimeOffset(2026, 10, 16, 12, 0, 0, TimeSpan.Zero));

        Assert.Contains("SUMMARY:Line one\\nmore\\; a\\\\b\\, c\r\n", ics);
        Assert.DoesNotContain("Done already", ics);
        Assert.Contains("DESCRIPTION:Turns 40\r\n", ics);
        Assert.All(ics.Split("\r\n"), line => Assert.True(System.Text.Encoding.UTF8.GetByteCount(line) <= 75, line));
        // Unfolded, the long title is whole again.
        Assert.Contains("SUMMARY:" + new string('é', 60), ics.Replace("\r\n ", string.Empty));
    }
}
