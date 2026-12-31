# Calendar

The Calendar module (T103, schema `calendar`) has events, and one view of the dated things of all modules. An event is
of whole days (`allDay`, `startDate`, `endDate`) or has a time (`startsAt`, `endsAt`, and its `timeZone`). It can repeat
with an iCalendar RRULE (`FREQ=WEEKLY;BYDAY=TU`; daily, weekly, monthly, or yearly). A repeated event repeats at the
same local time in its zone, also over a change of summer time. One occurrence can be skipped.

**Time zones.** The repeats run on the local clock (Ical.Net), and this machine's time zone data (`TimeZoneInfo`) makes
each local time a moment. Ical.Net has an older copy of the zone rules (NodaTime): with it, Alberta, which keeps UTC-6
from November 2026 (tzdata 2026c), would be an hour off. Keep the `tzdata` of the image current.
The `UNTIL` of a rule is a moment in UTC: the repeat compares it with the starts on the event's local clock.

**Sources.** Each module gives its dated things through `ICalendarSource` (`Hestia.Modules.Calendar.Contracts`), in
its `AddServices`: Tasks (`task-due`: open tasks on their due day), People (`birthday` every year, `reach-out`,
`loan-due`), Documents (`document-expires`), Home (`warranty-ends`). The Money items are in this module
(`FinanceCalendarSource`): it reads the payments of the GIC issuers with `IFinanceQueries`, as the other modules read
finance (`gic-maturity`, and `gic-interest` for each interest payment; no amount, because the clients show the text as
it is and an amount would not follow their privacy mode). The Calendar calls them at the same time; a source
that fails or is slow (`Calendar:SourceTimeout`, 10 s) gives nothing, and the answer marks its module `Failed`.
Other modules read the view with `ICalendarQueries` (Today, T106).

**Import.** `POST /api/calendar/import` with `{ "ics": "<text of an .ics file>", "dryRun": false }` reads every
VEVENT: time zones (IANA, or Windows names from Outlook; a time without a zone is in the host's zone), RRULE, and EXDATE.
A new import of the same UID updates the event, so the same invitation twice gives one event. `STATUS:CANCELLED` or
`METHOD:CANCEL` deletes it. A changed occurrence (RECURRENCE-ID) is its own event, and the repeated event skips that
day. A repeat faster than daily, or a rule that gives no date (`FREQ=DAILY;BYMONTH=2;BYMONTHDAY=30`), is skipped, with
the reason; the API refuses such a rule too. An event whose occurrences cannot be computed is left out of the view, and
the other events still show. `dryRun: true` only says what would change.

**Endpoints** (prefix `/api/calendar`; a read-only user can call the GET endpoints only):

| Endpoint | Description |
| --- | --- |
| `GET /?from=&to=` | The items from one day to another (both included; default today and 30 days later; at most 400 days): by first day, then the whole-day items, then by time. Each item has `module`, `kind`, `title`, `text`, the days and times, `link`, and for an event its `eventId`. |
| `POST /events`, `GET /events/{id}`, `PUT /events/{id}`, `DELETE /events/{id}` | An event. `PUT` replaces all values of all occurrences; the skipped days stay. |
| `POST /events/{id}/skip` | `{ "date": "2026-10-27" }`: that occurrence of a repeated event does not happen. `date` is the `startDate` that the calendar shows (a day of the host's zone); `skippedDates` has its day in the event's own zone. |
| `GET /feed.ics?token=` | The calendar feed (see below): an `.ics` file that a calendar app subscribes to. |
| `POST /import` | Imports an `.ics` text (see above). The answer has the counts and each event with its action (`Add`, `Update`, `Same`, `Delete`, `Skip`). |

**Calendar feed.** `GET /api/calendar/feed.ics` gives the items of all modules (events, tasks, birthdays, documents,
subscription charges) as one iCalendar file, from `Calendar:Feed:PastDays` (30) before today to
`Calendar:Feed:FutureDays` (365) after. Each item is a VEVENT with a stable UID (`<item id>@hestia`), so a new read
updates the items in place. Whole-day items are whole-day events; done items are left out. No amount is in the feed.
A calendar app (Google Calendar, Apple Calendar, Outlook, Thunderbird) cannot send a cookie or a header, so set
`Identity:FeedToken` (Docker: `HESTIA_FEED_TOKEN`, see [Sign-in](sign-in.md)) and subscribe to:

```text
https://<your host>/api/calendar/feed.ics?token=<feed token>
```

The app reads it again about every hour (`REFRESH-INTERVAL`); Google Calendar can take longer.

| Setting (`Calendar:Feed` section) | Default | Description |
| --- | --- | --- |
| `PastDays` | `30` | The days before today in the feed. |
| `FutureDays` | `365` | The days after today in the feed. `PastDays + FutureDays + 1` must be 400 or less. |
| `Name` | `Hestia` | The name of the calendar in the app (`X-WR-CALNAME`). |
