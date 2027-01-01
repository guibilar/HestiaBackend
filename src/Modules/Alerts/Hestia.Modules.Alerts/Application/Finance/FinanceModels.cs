namespace Hestia.Modules.Alerts.Application.Finance;

// The parts of the finance answers that the finance alert rules read (the Finance module contracts);
// enums by name. Fields that the rules do not use are left out.
// The Today module has its own copy of the reports that its tiles read: each module keeps its own view of finance.

/// <summary><c>POST /api/Budget/Filter</c> (a finance read-only query).</summary>
public sealed record BudgetPage
{
    public List<Budget> Items { get; init; } = [];
}

/// <param name="TotalAmount">The limit of the budget in its current period.</param>
/// <param name="TotalRemaining">The limit less the spending (below zero when the spending is over the limit).</param>
public sealed record Budget(Guid Id, string Name, decimal PercentageUsed, decimal TotalAmount = 0, decimal TotalRemaining = 0);

/// <summary>The body of <c>POST /api/Budget/Filter</c>: all active budgets, as the web dashboard asks.</summary>
/// <summary><c>GET /api/Reports/uncategorised</c>.</summary>
public sealed record UncategorisedReport(int TransactionCount);

/// <summary><c>IFinanceQueries.GetRecurringAsync</c>.</summary>
public sealed record RecurringReport
{
    public List<RecurringPayment> Payments { get; init; } = [];
}

/// <param name="Status">"Active", "Late", or "Stopped".</param>
public sealed record RecurringPayment(string Name, string Status, PriceChange? PriceChange);

/// <param name="Since">The day of the first charge at the new price (midnight UTC).</param>
public sealed record PriceChange(decimal From, decimal To, DateTime Since);

/// <summary>One item of <c>GET /api/Accounts</c>.</summary>
/// <param name="Format">The statement format: "Manual" for an account without imports.</param>
/// <param name="LastTransactionDate">The day of the latest transaction (midnight UTC).</param>
/// <param name="LastImportedAt">When a statement was last imported (UTC).</param>
public sealed record Account(Guid Id, string Name, string Format, DateTime? LastTransactionDate, DateTime? LastImportedAt,
    AccountBalance? Balance);

/// <param name="Date">The day of the balance (midnight UTC).</param>
public sealed record AccountBalance(DateTime Date, decimal Amount);

/// <summary><c>GET /api/Reports/gic-ladder</c>: the GICs that are not paid out, by maturity date.</summary>
public sealed record GicLadder
{
    public List<Gic> Rungs { get; init; } = [];
}

/// <summary><c>GET /api/Reports/gic-insurance</c>: the groups of GICs (one issuer, one plan) above the CDIC limit.</summary>
public sealed record GicInsurance
{
    public List<GicInsuranceGroup> OverLimit { get; init; } = [];
}

/// <param name="Plan">"None", "Tfsa", "Rrsp" or "Fhsa".</param>
/// <param name="MaturityValue">What the GICs of the group pay at maturity.</param>
/// <param name="OverLimit">The part above the limit.</param>
public sealed record GicInsuranceGroup(string Issuer, string Plan, decimal MaturityValue, decimal OverLimit);

/// <param name="Status">"Upcoming" or "Active".</param>
/// <param name="DaysToMaturity">From today.</param>
/// <param name="MaturityValue">What the issuer pays at maturity.</param>
/// <param name="Renewed">The GIC has a renewal: the money goes into another GIC at maturity.</param>
public sealed record Gic(Guid Id, string Issuer, string Status, DateOnly MaturityDate, int DaysToMaturity, decimal MaturityValue,
    bool Renewed = false);
