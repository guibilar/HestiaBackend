using Hestia.Modules.Finance.Contracts;

namespace Hestia.Testing;

/// <summary>
/// Sample finance data for the tests of Today and Alerts: the answers of the finance queries for the 5th of
/// September 2026, 12:00 in Toronto. <see cref="Fake"/> gives a <see cref="FakeFinance"/> with them.
/// </summary>
public static class FinanceData
{
    /// <summary>The time of the test clock: Saturday the 5th of September 2026, 12:00 in Toronto.</summary>
    public static readonly DateTimeOffset Now = new(2026, 9, 5, 16, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 9, 5);
    public const string TimeZone = "America/Toronto";

    public static readonly Guid GroceriesId = Guid.Parse("0199a1a1-0000-7000-8000-000000000001");
    public static readonly Guid FuelId = Guid.Parse("0199a1a1-0000-7000-8000-000000000002");
    public static readonly Guid TfsaId = Guid.Parse("0199a1a1-0000-7000-8000-000000000003");
    public static readonly Guid ChequingId = Guid.Parse("0199a1a1-0000-7000-8000-000000000004");

    /// <summary>The queries that the Today tiles read.</summary>
    public static readonly string[] TileQueries =
    [
        FinanceQuery.GetCurrentMonthSpending,
        FinanceQuery.GetMonthlySpending,
        FinanceQuery.GetCashFlow,
        FinanceQuery.GetNetWorth,
        FinanceQuery.FilterBudgets,
        FinanceQuery.GetGicLadder
    ];

    /// <summary>The queries that the agenda of Today reads, through the Calendar: the GIC maturities and interest payments.</summary>
    public static readonly string[] AgendaQueries = [FinanceQuery.GetGicEvents];

    /// <summary>The queries that the finance alert rules read (T15).</summary>
    public static readonly string[] AlertQueries =
    [
        FinanceQuery.FilterBudgets,
        FinanceQuery.GetUncategorised,
        FinanceQuery.GetGicLadder,
        FinanceQuery.GetGicInsurance,
        FinanceQuery.GetRecurring,
        FinanceQuery.GetAccounts
    ];

    /// <summary>A fake with the sample data.</summary>
    public static FakeFinance Fake() => new()
    {
        CurrentMonthSpending = new MonthlyCategorizedGraphData
        {
            MonthlyData = [Spending("Sep 2026", 400m)],
            AverageMonthlyTotal = 400m,
            AveragedMonths = 1,
            AverageIncludesCurrentMonth = true,
            PreviousMonthToDateTotal = 500m
        },
        MonthlySpending = new MonthlyCategorizedGraphData
        {
            MonthlyData = [Spending("Aug 2026", 3000m), Spending("Sep 2026", 400m)],
            AverageMonthlyTotal = 3000m,
            AveragedMonths = 8,
            AverageIncludesCurrentMonth = false
        },
        CashFlow = new CashFlowReport
        {
            Months =
            [
                new CashFlowMonth { Month = "Aug 2026", Income = 4000m, Spending = 3000m, Net = 1000m },
                new CashFlowMonth { Month = "Sep 2026", Income = 2000m, Spending = 400m, Net = 1600m }
            ],
            AverageMonthlyIncome = 4000m,
            AverageMonthlySpending = 3000m,
            AverageMonthlyNet = 1000m,
            AveragedMonths = 8
        },
        NetWorth = new NetWorthReport
        {
            Assets = 11000m,
            Liabilities = 500m,
            NetWorth = 10500m,
            Months =
            [
                new NetWorthMonth { Month = "Aug 2026", Date = Utc(2026, 8, 31), Assets = 10500m, Liabilities = 500m, NetWorth = 10000m, AccountsCounted = 2 },
                new NetWorthMonth { Month = "Sep 2026", Date = Utc(2026, 9, 5), Assets = 11000m, Liabilities = 500m, NetWorth = 10500m, AccountsCounted = 2 }
            ]
        },
        Budgets = [Budget(GroceriesId, "Groceries", 150m, 180m, 120m), Budget(FuelId, "Fuel", 200m, 100m, 50m)],
        Uncategorised = new UncategorisedReport { TransactionCount = 1 },
        Recurring = new RecurringReport
        {
            Payments =
            [
                Payment("NETFLIX", Utc(2026, 8, 20)),
                // Too long ago to mention.
                Payment("OLD GYM", Utc(2026, 3, 20)),
                // Stopped: no mention.
                Payment("STOPPED", Utc(2026, 8, 25), RecurringStatus.Stopped)
            ],
            MonthlyTotal = 18.99m,
            YearlyTotal = 227.88m
        },
        Accounts =
        [
            // A quiet Wealthsimple account: its statements reach June 30th only.
            new AccountOutputDto
            {
                Id = TfsaId, Name = "TFSA", Type = AccountType.Investment, Format = StatementFormat.Wealthsimple, Plan = RegisteredPlan.Tfsa,
                Balance = new AccountBalanceOutputDto { Id = Guid.NewGuid(), Date = Utc(2026, 6, 30), Amount = 100m }
            },
            // Imported on August 27th (11:00 in Toronto): 9 days before September 5th.
            new AccountOutputDto
            {
                Id = ChequingId, Name = "Chequing", Type = AccountType.Chequing, Format = StatementFormat.Cibc, TransactionCount = 3,
                LastTransactionDate = Utc(2026, 8, 26), LastImportedAt = Utc(2026, 8, 27, 15)
            }
        ]
    };

    /// <summary>A day (or an hour of it) in UTC, as finance writes its dates.</summary>
    public static DateTime Utc(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    /// <summary>An active monthly budget.</summary>
    public static BudgetOutputDto Budget(Guid id, string name, decimal amount, decimal spent, decimal used) => new()
    {
        Id = id, Name = name, Description = "", Status = Status.Active, Period = BudgetPeriod.Monthly,
        TotalAmount = amount, TotalSpent = spent, TotalRemaining = amount - spent, PercentageUsed = used
    };

    /// <summary>A monthly payment of 18.99 whose price changed (from 16.49) on its last date.</summary>
    public static RecurringPayment Payment(string name, DateTime since, RecurringStatus status = RecurringStatus.Active) => new()
    {
        Name = name, Cadence = RecurringCadence.Monthly, Status = status, Amount = 18.99m, FirstDate = Utc(2025, 1, 20),
        LastDate = since, LastAmount = 18.99m, NextDate = Utc(2026, 9, 20), Count = 20, MonthlyCost = 18.99m, YearlyCost = 227.88m,
        PriceChange = new PriceChange { From = 16.49m, To = 18.99m, Since = since }
    };

    /// <summary>A transaction, with the fields that the other modules show.</summary>
    public static TransactionOutputDto Transaction(Guid id, DateTime date, string description, decimal amount, string? category = null,
        string account = "Visa") => new()
    {
        Id = id, Date = date, Description = description, Amount = amount, AccountName = account,
        Category = new CategoryReferenceDto { Id = Guid.NewGuid(), Name = category ?? "Other", Color = "#888888" }
    };

    private static MonthDataPoint Spending(string month, decimal total) =>
        new() { Month = month, Total = total, CategoryValues = new Dictionary<string, decimal> { ["Groceries"] = total } };
}
