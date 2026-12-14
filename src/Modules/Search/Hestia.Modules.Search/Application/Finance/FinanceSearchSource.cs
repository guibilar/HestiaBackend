using System.Globalization;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Search.Contracts;

namespace Hestia.Modules.Search.Application.Finance;

/// <summary>
/// The Money hits of the search (T17), through <see cref="IFinanceQueries"/> (D13): first the GICs whose issuer, note, or
/// account has the text, by maturity date (<see cref="IFinanceQueries.GetGicsAsync"/>); then the transactions whose
/// description has the text, newest first (<see cref="IFinanceQueries.FilterTransactionsAsync"/> with a description).
/// </summary>
public sealed class FinanceSearchSource(IFinanceQueries finance) : ISearchSource
{
    public const string ModuleName = "Money";

    public string Module => ModuleName;

    /// <summary>First (D11).</summary>
    public int Order => 0;

    public async Task<SearchHits> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var gicsTask = finance.GetGicsAsync(cancellationToken);
        var pageTask = finance.FilterTransactionsAsync(
            new TransactionFilterDto { Description = text, Page = 1, PageSize = limit }, cancellationToken);
        var gics = (await gicsTask).Where(g => Has(g.Issuer, text) || Has(g.Note, text) || Has(g.AccountName, text)).ToList();
        var page = await pageTask;

        var hits = gics.Take(limit).Select(GicHit).ToList();
        hits.AddRange(page.Items.Take(limit - hits.Count).Select(t => new SearchHit(
            $"money.transaction.{t.Id:D}",
            ModuleName,
            "transaction",
            t.Description,
            $"{t.Category.Name} · {t.AccountName}",
            DateOnly.FromDateTime(t.Date.Kind == DateTimeKind.Local ? t.Date.ToUniversalTime() : t.Date),
            t.Amount,
            $"/money/transactions?id={t.Id:D}")));
        return new SearchHits(hits, gics.Count + page.TotalCount);
    }

    private static bool Has(string? value, string text) => value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>"EQ Bank GIC · 4.25%", "Brokerage · matures Oct 1, 2027", on its maturity (or cash-out) day, with its principal.</summary>
    private static SearchHit GicHit(GicOutputDto gic)
    {
        var end = gic.CashedOn ?? gic.MaturityDate;
        var when = gic.CashedOn is not null ? "cashed" : gic.Status == GicStatus.Matured ? "matured" : "matures";
        var kind = gic.Kind switch { GicKind.TermDeposit => "term deposit", GicKind.Bond => "bond", _ => "GIC" };
        return new SearchHit(
            $"money.gic.{gic.Id:D}",
            ModuleName,
            "gic",
            $"{gic.Issuer} {kind} · {gic.Rate.ToString("0.###", CultureInfo.InvariantCulture)}%",
            $"{gic.AccountName} · {when} {end.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)}",
            end,
            gic.Principal,
            $"/money/investments?gic={gic.Id:D}");
    }
}
