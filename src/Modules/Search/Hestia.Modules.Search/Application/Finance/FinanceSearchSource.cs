using global::Finance.Contracts.Inputs;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Search.Contracts;

namespace Hestia.Modules.Search.Application.Finance;

/// <summary>
/// The Money hits of the search (T17): the transactions whose description has the text, newest first
/// (<see cref="IFinanceQueries.FilterTransactionsAsync"/> with a description; D13).
/// </summary>
public sealed class FinanceSearchSource(IFinanceQueries finance) : ISearchSource
{
    public const string ModuleName = "Money";

    public string Module => ModuleName;

    /// <summary>First (D11).</summary>
    public int Order => 0;

    public async Task<SearchHits> SearchAsync(string text, int limit, CancellationToken cancellationToken)
    {
        var page = await finance.FilterTransactionsAsync(
            new TransactionFilterDto { Description = text, Page = 1, PageSize = limit }, cancellationToken);
        var hits = page.Items.Select(t => new SearchHit(
            $"money.transaction.{t.Id:D}",
            ModuleName,
            "transaction",
            t.Description,
            $"{t.Category.Name} · {t.AccountName}",
            DateOnly.FromDateTime(t.Date.Kind == DateTimeKind.Local ? t.Date.ToUniversalTime() : t.Date),
            t.Amount,
            $"/money/transactions?id={t.Id:D}")).ToList();
        return new SearchHits(hits, page.TotalCount);
    }
}
