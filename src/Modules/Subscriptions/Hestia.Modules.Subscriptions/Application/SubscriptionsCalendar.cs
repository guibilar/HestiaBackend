using Hestia.Modules.Calendar.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Subscriptions.Contracts;

namespace Hestia.Modules.Subscriptions.Application;

/// <summary>
/// The Calendar items of the module: each charge of a tracked subscription that is not stopped, from its next charge on,
/// at its cadence. No amount is shown: the Calendar (and its feed) can be on another device.
/// </summary>
public sealed class SubscriptionsCalendar(SubscriptionService service) : ICalendarSource
{
    public const string Kind = "subscription-charge";

    public string Module => RenewalAlerts.ModuleName;

    public async Task<CalendarItems> ListAsync(CalendarRange range, CancellationToken cancellationToken)
    {
        var items = new List<CalendarItem>();
        // The agenda on Today reads the Calendar at each answer: no Finance read when nothing is tracked.
        if (!await service.AnyTrackedAsync(cancellationToken))
        {
            return new CalendarItems(items);
        }
        var entries = await service.EntriesAsync(cancellationToken);
        foreach (var entry in entries.Where(e => e is { Decision: SubscriptionDecision.Tracked, Stopped: false }))
        {
            var first = DateOnly.FromDateTime(entry.Payment.NextDate);
            for (var n = 0; ; n++)
            {
                var day = Step(first, entry.Payment.Cadence, n);
                if (day > range.To)
                {
                    break;
                }
                if (day >= range.From)
                {
                    items.Add(CalendarItem.Day($"subscriptions.charge.{entry.Id}.{day:yyyyMMdd}", Module, Kind,
                        $"{entry.Name} renews", entry.Payment.Cadence.ToString(), day, RenewalAlerts.Link));
                }
            }
        }
        return new CalendarItems(items);
    }

    /// <summary>The <paramref name="n"/>th charge after <paramref name="first"/> (n = 0: the first one).</summary>
    public static DateOnly Step(DateOnly first, RecurringCadence cadence, int n) => cadence switch
    {
        RecurringCadence.Weekly => first.AddDays(7 * n),
        RecurringCadence.Biweekly => first.AddDays(14 * n),
        RecurringCadence.Monthly => first.AddMonths(n),
        RecurringCadence.Quarterly => first.AddMonths(3 * n),
        _ => first.AddYears(n)
    };
}
