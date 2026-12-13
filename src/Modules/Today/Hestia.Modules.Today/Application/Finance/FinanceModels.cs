namespace Hestia.Modules.Today.Application.Finance;

// The parts of the finance answers that the finance tiles read (the Finance module contracts);
// enums by name. Fields that the tiles do not use are left out.
// The Alerts module has its own copy of the reports that its finance rules read (T15).

/// <summary><c>GET /api/Reports/current-month-categorized-graph</c> and <c>monthly-categorized-graph</c>.</summary>
public sealed record CategorizedReport
{
    public List<MonthTotal> MonthlyData { get; init; } = [];
    public decimal AverageMonthlyTotal { get; init; }

    /// <summary>True when no month of the year is over yet (January): the average is of the running month.</summary>
    public bool AverageIncludesCurrentMonth { get; init; }

    /// <summary>Current-month report only: last month up to the same day of the month.</summary>
    public decimal? PreviousMonthToDateTotal { get; init; }
}

public sealed record MonthTotal(string Month, decimal Total);

/// <summary><c>GET /api/Reports/cash-flow</c>.</summary>
public sealed record CashFlowReport
{
    public List<CashFlowMonth> Months { get; init; } = [];
}

/// <param name="Month">"Oct 2026".</param>
public sealed record CashFlowMonth(string Month, decimal Income, decimal Spending, decimal Net);

/// <summary><c>GET /api/Reports/net-worth</c>.</summary>
public sealed record NetWorthReport
{
    public decimal NetWorth { get; init; }

    /// <summary>Oldest first; the current month is the last.</summary>
    public List<NetWorthMonth> Months { get; init; } = [];
}

public sealed record NetWorthMonth(string Month, decimal NetWorth, int AccountsCounted);

/// <summary><c>GET /api/Reports/gic-ladder</c>: the GICs that are held today (bought, and not paid out).</summary>
/// <param name="Count">How many GICs are held.</param>
/// <param name="TotalValue">Their value today.</param>
/// <param name="Next">The one that matures first; null without a GIC.</param>
public sealed record GicLadder(int Count, decimal TotalValue, GicMaturity? Next);

public sealed record GicMaturity(string Issuer, DateOnly MaturityDate, decimal MaturityValue);

/// <summary><c>POST /api/Budget/Filter</c> (a finance read-only query).</summary>
public sealed record BudgetPage
{
    public List<Budget> Items { get; init; } = [];
}

public sealed record Budget(Guid Id, string Name, decimal PercentageUsed);

/// <summary>The body of <c>POST /api/Budget/Filter</c>: all active budgets, as the web dashboard asks.</summary>
