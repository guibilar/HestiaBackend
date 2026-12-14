using System.Collections.Concurrent;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Testing;

/// <summary>
/// The finance queries (<see cref="IFinanceQueries"/>) for the tests of the other modules: it answers the data that a
/// test gives it, and records each call. Without data, every answer is empty.
/// </summary>
/// <remarks>
/// It does not filter: <see cref="FilterTransactionsAsync"/> answers <see cref="Transactions"/> as one page, whatever
/// the criteria. A test gives the rows that finance would answer, and checks the criteria in <see cref="Calls"/>.
/// Pass <see cref="HostSettings"/> to <see cref="HestiaApiFactory"/>: the host then uses this fake.
/// </remarks>
public sealed class FakeFinance : IFinanceQueries, IAsyncDisposable
{
    /// <summary>The setting that names the fake of a host.</summary>
    public const string Setting = "Testing:FakeFinance";

    private static readonly ConcurrentDictionary<string, FakeFinance> Fakes = new(StringComparer.Ordinal);

    private readonly string _id = Guid.NewGuid().ToString("N");
    private readonly ConcurrentQueue<FinanceCall> _calls = new();

    public FakeFinance() => Fakes[_id] = this;

    /// <summary>The page that <see cref="FilterTransactionsAsync"/> answers.</summary>
    public List<TransactionOutputDto> Transactions { get; set; } = [];

    /// <summary>The total count of that answer, when it is more than the rows of the page.</summary>
    public int? TransactionTotal { get; set; }

    /// <summary>The transactions that exist (<see cref="TransactionExistsAsync"/>), with the ones in <see cref="Transactions"/>.</summary>
    public ConcurrentDictionary<Guid, bool> KnownTransactions { get; } = new();

    public List<BudgetOutputDto> Budgets { get; set; } = [];
    public List<AccountOutputDto> Accounts { get; set; } = [];
    public RecurringReport Recurring { get; set; } = new();
    public UncategorisedReport Uncategorised { get; set; } = new();
    public ReviewReport Review { get; set; } = new();
    public MonthlyCategorizedGraphData CurrentMonthSpending { get; set; } = new();
    public MonthlyCategorizedGraphData MonthlySpending { get; set; } = new();
    public CashFlowReport CashFlow { get; set; } = new();
    public NetWorthReport NetWorth { get; set; } = new();
    public GicLadderReport GicLadder { get; set; } = new();

    public GicInsuranceReport GicInsurance { get; set; } = new() { Limit = 100_000m };

    /// <summary>All GICs (<see cref="GetGicsAsync"/>).</summary>
    public List<GicOutputDto> Gics { get; set; } = [];

    /// <summary>The GICs that exist (<see cref="GicExistsAsync"/>).</summary>
    public ConcurrentDictionary<Guid, bool> KnownGics { get; } = new();

    /// <summary>All GIC events; <see cref="GetGicEventsAsync"/> gives the ones of the days asked.</summary>
    public List<GicEvent> GicEvents { get; set; } = [];

    /// <summary>The queries that throw (<see cref="FinanceQuery"/> names).</summary>
    public ConcurrentDictionary<string, bool> Failing { get; } = new(StringComparer.Ordinal);

    /// <summary>True: every query throws, as when the finance tables cannot be read.</summary>
    public bool FailAll { get; set; }

    /// <summary>The calls, in order.</summary>
    public IReadOnlyList<FinanceCall> Calls => _calls.ToList();

    /// <summary>The criteria of the calls of one query.</summary>
    public IEnumerable<T> Arguments<T>(string query) => Calls.Where(call => call.Query == query).Select(call => call.Argument).OfType<T>();

    /// <summary>The host settings that make the host use this fake.</summary>
    public Dictionary<string, string?> HostSettings(IReadOnlyDictionary<string, string?>? more = null)
    {
        var settings = new Dictionary<string, string?> { [Setting] = _id };
        foreach (var (key, value) in more ?? new Dictionary<string, string?>())
        {
            settings[key] = value;
        }
        return settings;
    }

    /// <summary>The fake that these host settings name, or null.</summary>
    public static FakeFinance? For(IReadOnlyDictionary<string, string?>? settings) =>
        settings is not null && settings.TryGetValue(Setting, out var id) && id is not null && Fakes.TryGetValue(id, out var fake)
            ? fake
            : null;

    public Task<PaginatedList<TransactionOutputDto>> FilterTransactionsAsync(TransactionFilterDto filter, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.FilterTransactions, filter, cancellationToken, () =>
        {
            var items = Transactions.ToList();
            return Page(items, filter.Page, filter.PageSize, TransactionTotal ?? items.Count);
        });

    public Task<bool> TransactionExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.TransactionExists, id, cancellationToken,
            () => KnownTransactions.ContainsKey(id) || Transactions.Any(transaction => transaction.Id == id));

    public Task<PaginatedList<BudgetOutputDto>> FilterBudgetsAsync(BudgetFilterDto filter, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.FilterBudgets, filter, cancellationToken, () =>
        {
            var items = Budgets.ToList();
            return Page(items, filter.Page, filter.PageSize, items.Count);
        });

    public Task<List<AccountOutputDto>> GetAccountsAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetAccounts, null, cancellationToken, () => Accounts.ToList());

    public Task<RecurringReport> GetRecurringAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetRecurring, null, cancellationToken, () => Recurring);

    public Task<UncategorisedReport> GetUncategorisedAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetUncategorised, null, cancellationToken, () => Uncategorised);

    public Task<ReviewReport> GetReviewAsync(int? year, int? month, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetReview, new ReviewPeriod(year, month), cancellationToken, () => Review);

    public Task<MonthlyCategorizedGraphData> GetCurrentMonthSpendingAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetCurrentMonthSpending, null, cancellationToken, () => CurrentMonthSpending);

    public Task<MonthlyCategorizedGraphData> GetMonthlySpendingAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetMonthlySpending, null, cancellationToken, () => MonthlySpending);

    public Task<CashFlowReport> GetCashFlowAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetCashFlow, null, cancellationToken, () => CashFlow);

    public Task<NetWorthReport> GetNetWorthAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetNetWorth, null, cancellationToken, () => NetWorth);

    public Task<GicLadderReport> GetGicLadderAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetGicLadder, null, cancellationToken, () => GicLadder);

    public Task<GicInsuranceReport> GetGicInsuranceAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetGicInsurance, null, cancellationToken, () => GicInsurance);

    public Task<List<GicOutputDto>> GetGicsAsync(CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetGics, null, cancellationToken, () => Gics.ToList());

    public Task<bool> GicExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GicExists, id, cancellationToken, () => KnownGics.ContainsKey(id));

    public Task<List<GicEvent>> GetGicEventsAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default) =>
        Answer(FinanceQuery.GetGicEvents, (from, to), cancellationToken, () => GicEvents.Where(e => e.Date >= from && e.Date <= to).ToList());

    private Task<T> Answer<T>(string query, object? argument, CancellationToken cancellationToken, Func<T> answer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _calls.Enqueue(new FinanceCall(query, argument));
        return FailAll || Failing.ContainsKey(query)
            ? Task.FromException<T>(new FakeFinanceException(query))
            : Task.FromResult(answer());
    }

    private static PaginatedList<T> Page<T>(List<T> items, int page, int pageSize, int total) =>
        new() { Items = items, Page = page, PageSize = pageSize, TotalCount = total };

    public ValueTask DisposeAsync()
    {
        Fakes.TryRemove(_id, out _);
        return ValueTask.CompletedTask;
    }
}

/// <summary>The names of the finance queries, for <see cref="FakeFinance.Failing"/> and <see cref="FinanceCall.Query"/>.</summary>
public static class FinanceQuery
{
    public const string FilterTransactions = nameof(IFinanceQueries.FilterTransactionsAsync);
    public const string TransactionExists = nameof(IFinanceQueries.TransactionExistsAsync);
    public const string FilterBudgets = nameof(IFinanceQueries.FilterBudgetsAsync);
    public const string GetAccounts = nameof(IFinanceQueries.GetAccountsAsync);
    public const string GetRecurring = nameof(IFinanceQueries.GetRecurringAsync);
    public const string GetUncategorised = nameof(IFinanceQueries.GetUncategorisedAsync);
    public const string GetReview = nameof(IFinanceQueries.GetReviewAsync);
    public const string GetCurrentMonthSpending = nameof(IFinanceQueries.GetCurrentMonthSpendingAsync);
    public const string GetMonthlySpending = nameof(IFinanceQueries.GetMonthlySpendingAsync);
    public const string GetCashFlow = nameof(IFinanceQueries.GetCashFlowAsync);
    public const string GetNetWorth = nameof(IFinanceQueries.GetNetWorthAsync);
    public const string GetGicLadder = nameof(IFinanceQueries.GetGicLadderAsync);
    public const string GetGicInsurance = nameof(IFinanceQueries.GetGicInsuranceAsync);
    public const string GicExists = nameof(IFinanceQueries.GicExistsAsync);
    public const string GetGics = nameof(IFinanceQueries.GetGicsAsync);
    public const string GetGicEvents = nameof(IFinanceQueries.GetGicEventsAsync);
}

/// <summary>One call of a finance query: its name (<see cref="FinanceQuery"/>) and its criteria (a filter, an id, a period, or null).</summary>
public sealed record FinanceCall(string Query, object? Argument);

/// <summary>The period of a review query.</summary>
public sealed record ReviewPeriod(int? Year, int? Month);

/// <summary>The failure of a query that a test made fail.</summary>
public sealed class FakeFinanceException(string query) : Exception($"The fake finance failed {query} on purpose.");
