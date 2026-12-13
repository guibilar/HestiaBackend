using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Today.Contracts;
using Microsoft.Extensions.Logging;

namespace Hestia.Modules.Today.Application.Finance;

/// <summary>
/// The finance (Money) tiles of Today. The provider lives in the Today module. It reads the finance reports through
/// <see cref="IFinanceQueries"/> (D13), all at the same time, and never reads the finance tables. A report that does not load leaves its tile without a value, and the other
/// tiles still show. The finance "Needs attention" items come from the Alerts module (T15).
/// </summary>
public sealed class FinanceTodayCards(IFinanceQueries finance, ILogger<FinanceTodayCards> logger) : ITodayCardProvider
{
    public string Module => FinanceCards.Module;

    /// <summary>First on Today (D11).</summary>
    public int Order => 0;

    public async Task<TodayModuleCards> GetCardsAsync(TodayContext context, CancellationToken cancellationToken)
    {
        // The same reports as the web dashboard.
        var month = Load(async () => Categorized(await finance.GetCurrentMonthSpendingAsync(cancellationToken)));
        var year = Load(async () => Categorized(await finance.GetMonthlySpendingAsync(cancellationToken)));
        var cashFlow = Load(async () => CashFlow(await finance.GetCashFlowAsync(cancellationToken)));
        var netWorth = Load(async () => NetWorth(await finance.GetNetWorthAsync(cancellationToken)));
        var budgets = Load(async () => new BudgetPage
        {
            Items = (await finance.FilterBudgetsAsync(new BudgetFilterDto { Status = Status.Active, Page = 1, PageSize = 1000 }, cancellationToken))
                .Items.Select(b => new Budget(b.Id, b.Name, b.PercentageUsed)).ToList()
        });

        var gics = Load(async () => Gics(await finance.GetGicLadderAsync(cancellationToken)));

        await Task.WhenAll(month, year, cashFlow, netWorth, budgets, gics);

        var inputs = new FinanceCards.Inputs(month.Result, year.Result, cashFlow.Result, netWorth.Result, budgets.Result, gics.Result);
        object?[] all = [inputs.Month, inputs.Year, inputs.CashFlow, inputs.NetWorth, inputs.Budgets, inputs.Gics];
        if (all.All(part => part is null))
        {
            // No finance report loaded: the whole module failed, not empty tiles.
            throw new InvalidOperationException("Finance gave none of the reports for the Today tiles.");
        }
        return new TodayModuleCards(FinanceCards.Make(inputs, context.Date), Complete: all.All(part => part is not null));
    }

    /// <summary>One finance report, or null when finance did not give it (the error is in the log).</summary>
    private async Task<T?> Load<T>(Func<Task<T>> request) where T : class
    {
        try
        {
            return await request();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Today: a finance report did not load ({Type})", typeof(T).Name);
            return null;
        }
    }

    // The finance answers as the records that the tiles read (FinanceModels.cs).

    private static CategorizedReport Categorized(MonthlyCategorizedGraphData data) => new()
    {
        MonthlyData = data.MonthlyData.Select(m => new MonthTotal(m.Month, m.Total)).ToList(),
        AverageMonthlyTotal = data.AverageMonthlyTotal,
        AverageIncludesCurrentMonth = data.AverageIncludesCurrentMonth,
        PreviousMonthToDateTotal = data.PreviousMonthToDateTotal
    };

    private static CashFlowReport CashFlow(global::Hestia.Modules.Finance.Contracts.CashFlowReport report) => new()
    {
        Months = report.Months.Select(m => new CashFlowMonth(m.Month, m.Income, m.Spending, m.Net)).ToList()
    };

    private static NetWorthReport NetWorth(global::Hestia.Modules.Finance.Contracts.NetWorthReport report) => new()
    {
        NetWorth = report.NetWorth,
        Months = report.Months.Select(m => new NetWorthMonth(m.Month, m.NetWorth, m.AccountsCounted)).ToList()
    };

    private static GicLadder Gics(GicLadderReport report)
    {
        // The GICs that are held today, as the net worth counts them: not one that is not bought yet.
        var held = report.Rungs.Where(rung => rung.Status == GicStatus.Active).ToList();
        return new GicLadder(
            held.Count,
            held.Sum(rung => rung.Value),
            held.FirstOrDefault() is { } next ? new GicMaturity(next.Issuer, next.MaturityDate, next.MaturityValue) : null);
    }
}
