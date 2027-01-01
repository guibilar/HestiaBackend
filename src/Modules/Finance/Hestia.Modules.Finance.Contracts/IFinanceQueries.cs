
namespace Hestia.Modules.Finance.Contracts;

/// <summary>
/// The one way for another module to read finance data (D13). Each method gives the same answer as the finance
/// endpoint in its remark, without a request. All methods only read. Each call uses its own service scope, so a module
/// can make some calls at the same time, and can call from background code (a consumer, a timer, a host command).
/// </summary>
/// <remarks>
/// Finance data is the same for every signed-in user, so a call needs no user. A filter with a value out of its range
/// (for example a page size of 0) fails with <c>InvalidInputException</c>, as the endpoint answers 400.
/// </remarks>
public interface IFinanceQueries
{
    /// <summary><c>POST /api/Transaction/Filter</c>: a page of the transactions that the filter picks.</summary>
    Task<PaginatedList<TransactionOutputDto>> FilterTransactionsAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default);

    /// <summary>True when a visible (not deleted) transaction has this id.</summary>
    Task<bool> TransactionExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/gic-insurance</c>: the GICs that are not matured, by issuer and plan, against the CDIC limit.</summary>
    Task<GicInsuranceReport> GetGicInsuranceAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Gics</c>: all GICs, matured ones included, by maturity date, with their amounts today.</summary>
    Task<List<GicOutputDto>> GetGicsAsync(CancellationToken cancellationToken = default);

    /// <summary>True when a GIC has this id.</summary>
    Task<bool> GicExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary><c>POST /api/Budget/Filter</c>: a page of the budgets, each with its totals.</summary>
    Task<PaginatedList<BudgetOutputDto>> FilterBudgetsAsync(BudgetFilterDto filter, CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Accounts</c>: all accounts, by kind then name.</summary>
    Task<List<AccountOutputDto>> GetAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>The payments that come again and again. No endpoint: <c>GET /api/subscriptions</c> shows them.</summary>
    Task<RecurringReport> GetRecurringAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/uncategorised</c>.</summary>
    Task<UncategorisedReport> GetUncategorisedAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/review</c>: a month, a year (<paramref name="year"/> alone), or the last complete month.</summary>
    Task<ReviewReport> GetReviewAsync(int? year, int? month, CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/current-month-categorized-graph</c>.</summary>
    Task<MonthlyCategorizedGraphData> GetCurrentMonthSpendingAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/monthly-categorized-graph</c>.</summary>
    Task<MonthlyCategorizedGraphData> GetMonthlySpendingAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/cash-flow</c>.</summary>
    Task<CashFlowReport> GetCashFlowAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/net-worth</c>.</summary>
    Task<NetWorthReport> GetNetWorthAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/gic-ladder</c>.</summary>
    Task<GicLadderReport> GetGicLadderAsync(CancellationToken cancellationToken = default);

    /// <summary><c>GET /api/Reports/gic-events</c>: the payments of the GIC issuers from a day to a day (both included).</summary>
    Task<List<GicEvent>> GetGicEventsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
}
