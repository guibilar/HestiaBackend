using System.Globalization;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Timeline.Contracts;
using Microsoft.Extensions.Logging;

namespace Hestia.Modules.Timeline.Application.Finance;

/// <summary>
/// The Money entries of the Timeline (T16). The source lives in the Timeline module and reads finance through
/// <see cref="IFinanceQueries"/> (D13):
/// <list type="bullet">
/// <item>each transaction of the days (<see cref="IFinanceQueries.FilterTransactionsAsync"/>), with its category and
/// account; a day of finance has no time;</item>
/// <item>"&lt;Month&gt; in review" on the first day of each month in the range, up to today (T82):
/// <see cref="IFinanceQueries.GetReviewAsync"/> for the month before, with its spending;</item>
/// <item>the GICs without a cash account: the purchase on the start date, each interest payment, and the maturity (or
/// the day that it was cashed early). A GIC with a cash account shows through the transactions that it adds.</item>
/// </list>
/// </summary>
public sealed class FinanceTimelineSource(IFinanceQueries finance, ILogger<FinanceTimelineSource> logger) : ITimelineSource
{
    public const string ModuleName = "Money";

    /// <summary>The most transactions on one page (finance's own page limit).</summary>
    public const int MaxTransactions = 1000;

    public string Module => ModuleName;

    public async Task<TimelineEntries> ListAsync(TimelineRange range, CancellationToken cancellationToken)
    {
        var filter = new TransactionFilterDto
        {
            StartDate = range.From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            EndDate = range.To.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            Page = 1,
            PageSize = MaxTransactions
        };
        var transactions = finance.FilterTransactionsAsync(filter, cancellationToken);
        var reviews = Task.WhenAll(MonthStarts(range).Select(day => ReviewAsync(day, cancellationToken)));
        var gics = GicEntriesAsync(range, cancellationToken);
        var page = await transactions;
        var reviewEntries = await reviews;
        var gicEntries = await gics;

        var entries = page.Items.Select(Entry).ToList();
        entries.AddRange(reviewEntries.Where(r => r.Entry is not null).Select(r => r.Entry!));
        entries.AddRange(gicEntries.Entries);
        // More transactions than one page: the oldest are missing.
        var complete = page.TotalCount <= page.Items.Count && reviewEntries.All(r => r.Loaded) && gicEntries.Loaded;
        return new TimelineEntries(entries, complete);
    }

    /// <summary>
    /// The latest transaction day before the range; or the first day of the month after it (the review of that month),
    /// when that day is also before the range.
    /// </summary>
    public async Task<DateOnly?> LatestBeforeAsync(TimelineRange range, CancellationToken cancellationToken)
    {
        // Finance sorts by date, newest first: the first transaction of the page is the latest.
        var filter = new TransactionFilterDto
        {
            EndDate = range.From.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
            Page = 1,
            PageSize = 1
        };
        var page = await finance.FilterTransactionsAsync(filter, cancellationToken);
        var days = page.Items.Select(t => Entry(t).Day).Where(d => d < range.From).ToList();
        if (await LatestGicDayBeforeAsync(range.From, cancellationToken) is { } gicDay)
        {
            days.Add(gicDay);
        }
        if (days.Count == 0)
        {
            return null;
        }
        var day = days.Max();
        var review = new DateOnly(day.Year, day.Month, 1).AddMonths(1);
        return review < range.From ? review : day;
    }

    private static TimelineEntry Entry(TransactionOutputDto t)
    {
        // Finance days are calendar days at midnight UTC.
        var day = DateOnly.FromDateTime(t.Date.Kind == DateTimeKind.Local ? t.Date.ToUniversalTime() : t.Date);
        return new TimelineEntry(
            $"money.transaction.{t.Id:D}",
            ModuleName,
            "transaction",
            day,
            null,
            t.Description,
            $"{t.Category.Name} · {t.AccountName}",
            t.Amount,
            $"/money/transactions?id={t.Id:D}");
    }

    /// <summary>The entries of the GICs without a cash account in the range; not loaded when finance failed (logged).</summary>
    private async Task<(bool Loaded, List<TimelineEntry> Entries)> GicEntriesAsync(TimelineRange range, CancellationToken cancellationToken)
    {
        try
        {
            var gics = (await finance.GetGicsAsync(cancellationToken)).Where(g => g.CashAccountId is null).ToDictionary(g => g.Id);
            if (gics.Count == 0)
            {
                return (true, []);
            }
            var entries = gics.Values
                .Where(g => g.StartDate >= range.From && g.StartDate <= range.To)
                .Select(g => new TimelineEntry(
                    $"money.gic-purchase.{g.Id:D}",
                    ModuleName,
                    "gic-purchase",
                    g.StartDate,
                    null,
                    $"{(g.RenewedFromId is null ? "Bought" : "Renewed")} {WithArticle(g.Kind)} · {g.Issuer}",
                    $"{g.Rate.ToString("0.###", CultureInfo.InvariantCulture)}% · {g.AccountName}",
                    -g.Principal,
                    GicLink(g.Id)))
                .ToList();
            foreach (var payment in await finance.GetGicEventsAsync(range.From, range.To, cancellationToken))
            {
                if (!gics.TryGetValue(payment.GicId, out var gic))
                {
                    continue;
                }
                var maturity = payment.Kind == GicEventKind.Maturity;
                var title = !maturity ? $"{KindName(gic.Kind)} interest" : gic.CashedOn is null ? $"{KindName(gic.Kind)} matured" : $"{KindName(gic.Kind)} cashed early";
                entries.Add(new TimelineEntry(
                    $"money.gic-{(maturity ? "maturity" : "interest")}.{gic.Id:D}.{payment.Date:yyyyMMdd}",
                    ModuleName,
                    maturity ? "gic-maturity" : "gic-interest",
                    payment.Date,
                    null,
                    $"{title} · {gic.Issuer}",
                    gic.AccountName,
                    payment.Amount,
                    GicLink(gic.Id)));
            }
            return (true, entries);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Timeline: the GICs did not load");
            return (false, []);
        }
    }

    /// <summary>The latest day before <paramref name="before"/> with a GIC entry, or null (also when finance failed).</summary>
    private async Task<DateOnly?> LatestGicDayBeforeAsync(DateOnly before, CancellationToken cancellationToken)
    {
        try
        {
            var gics = (await finance.GetGicsAsync(cancellationToken)).Where(g => g.CashAccountId is null && g.StartDate < before).ToList();
            if (gics.Count == 0)
            {
                return null;
            }
            var last = before.AddDays(-1);
            var ids = gics.Select(g => g.Id).ToHashSet();
            var payments = (await finance.GetGicEventsAsync(gics.Min(g => g.StartDate), last, cancellationToken))
                .Where(p => ids.Contains(p.GicId)).Select(p => p.Date);
            return gics.Select(g => g.StartDate).Concat(payments).Max();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Timeline: the GICs did not load");
            return null;
        }
    }

    private static string KindName(GicKind kind) => kind switch
    {
        GicKind.TermDeposit => "Term deposit",
        GicKind.Bond => "Bond",
        _ => "GIC",
    };

    /// <summary>"a GIC", "a term deposit", "a bond".</summary>
    private static string WithArticle(GicKind kind) => kind switch
    {
        GicKind.TermDeposit => "a term deposit",
        GicKind.Bond => "a bond",
        _ => "a GIC",
    };

    private static string GicLink(Guid id) => $"/money/investments?gic={id:D}";

    /// <summary>The first days of a month in the range: each has the review of the month before.</summary>
    public static IEnumerable<DateOnly> MonthStarts(TimelineRange range)
    {
        var first = new DateOnly(range.From.Year, range.From.Month, 1);
        if (first < range.From)
        {
            first = first.AddMonths(1);
        }
        for (var day = first; day <= range.To; day = day.AddMonths(1))
        {
            yield return day;
        }
    }

    /// <summary>
    /// "September in review" on October 1st. No entry for a month without purchases and spending (for example before the
    /// data starts); not loaded when finance did not give the review (the error is logged).
    /// </summary>
    private async Task<(bool Loaded, TimelineEntry? Entry)> ReviewAsync(DateOnly monthStart, CancellationToken cancellationToken)
    {
        var month = monthStart.AddMonths(-1);
        try
        {
            var review = await finance.GetReviewAsync(month.Year, month.Month, cancellationToken);
            if (review.Purchases == 0 && review.Spending == 0)
            {
                return (true, null);
            }
            var name = month.ToString("MMMM", CultureInfo.InvariantCulture);
            var text = review.Purchases == 1 ? "1 purchase" : $"{review.Purchases} purchases";
            if (review.NoSpendDays > 0)
            {
                text += review.NoSpendDays == 1 ? ", 1 day without spending" : $", {review.NoSpendDays} days without spending";
            }
            return (true, new TimelineEntry(
                $"money.month-review.{month:yyyy-MM}",
                ModuleName,
                "month-review",
                monthStart,
                null,
                $"{name} in review",
                text,
                -review.Spending,
                $"/money/review?year={month.Year}&month={month.Month}"));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Timeline: the review of {Month} did not load", month.ToString("yyyy-MM", CultureInfo.InvariantCulture));
            return (false, null);
        }
    }
}
