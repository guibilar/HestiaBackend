using Hestia.Modules.Calendar.Contracts;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Calendar.Application.Finance;

/// <summary>
/// The Money items of the Calendar: each GIC on the day it matures, and on each day it pays interest out. The source
/// lives in the Calendar module and reads finance through <see cref="IFinanceQueries"/> (D13).
/// </summary>
/// <remarks>
/// An item has no amount: the clients show the title and the text as they are, so an amount would not follow the
/// privacy mode of a client. The Investments page has the amounts.
/// </remarks>
public sealed class FinanceCalendarSource(IFinanceQueries finance) : ICalendarSource
{
    public const string ModuleName = "Money";
    public const string InvestmentsLink = "/money/investments";
    public const string MaturityKind = "gic-maturity";
    public const string InterestKind = "gic-interest";

    public string Module => ModuleName;

    public async Task<CalendarItems> ListAsync(CalendarRange range, CancellationToken cancellationToken)
    {
        var events = await finance.GetGicEventsAsync(range.From, range.To, cancellationToken);
        return new CalendarItems(events.Select(Item).ToList());
    }

    public static CalendarItem Item(GicEvent e) => e.Kind == GicEventKind.Maturity
        ? CalendarItem.Day($"money.{MaturityKind}.{e.GicId:D}", ModuleName, MaturityKind, $"{e.Issuer} GIC matures", e.AccountName,
            e.Date, InvestmentsLink)
        // A GIC pays interest on many days: the day makes the id unique.
        : CalendarItem.Day($"money.{InterestKind}.{e.GicId:D}.{e.Date:yyyyMMdd}", ModuleName, InterestKind,
            $"{e.Issuer} GIC interest", e.AccountName, e.Date, InvestmentsLink);
}
