using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Finance.Contracts;
using Microsoft.Extensions.Logging;

namespace Hestia.Modules.Alerts.Application.Finance;

/// <summary>
/// The finance (Money) alert rules. The source lives in the Alerts module. It reads five finance reports at the same
/// time through <see cref="IFinanceQueries"/> (D13, T42), and never reads the finance tables. It always checks everything: it ignores <see cref="AlertCheckContext.Target"/>.
/// </summary>
public sealed class FinanceAlertSource(IFinanceQueries finance, ILogger<FinanceAlertSource> logger) : IAlertSource
{
    public const string SourceName = "Money.Finance";

    public static readonly AlertSourceInfo Info = new(SourceName, FinanceAlertRules.Module, 0);

    public string Name => SourceName;

    public string Module => FinanceAlertRules.Module;

    /// <summary>First on Today (D11).</summary>
    public int Order => 0;

    public async Task<AlertCheckResult> CheckAsync(AlertCheckContext context, CancellationToken cancellationToken)
    {
        var budgets = Load(async () => FinanceMapping.Budgets(await finance.FilterBudgetsAsync(FinanceMapping.AllActiveBudgets(), cancellationToken)));
        var uncategorised = Load(async () => new UncategorisedReport((await finance.GetUncategorisedAsync(cancellationToken)).TransactionCount));
        var recurring = Load(async () => FinanceMapping.Recurring(await finance.GetRecurringAsync(cancellationToken)));
        var accounts = Load(async () => (await finance.GetAccountsAsync(cancellationToken)).Select(FinanceMapping.Account).ToList());
        var gics = Load(async () => FinanceMapping.Gics(await finance.GetGicLadderAsync(cancellationToken)));
        var insurance = Load(async () => FinanceMapping.Insurance(await finance.GetGicInsuranceAsync(cancellationToken)));

        await Task.WhenAll(budgets, uncategorised, recurring, accounts, gics, insurance);

        var inputs = new FinanceAlertRules.Inputs(budgets.Result, uncategorised.Result, recurring.Result, accounts.Result, gics.Result,
            insurance.Result);
        if (inputs is { Budgets: null, Uncategorised: null, Recurring: null, Accounts: null, Gics: null, Insurance: null })
        {
            // No finance report loaded: the check failed, and all finance alerts stay as they are.
            throw new InvalidOperationException("Finance gave none of the reports for the alerts.");
        }
        return FinanceAlertRules.Check(inputs, context.Date, context.TimeZone);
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
            logger.LogWarning(exception, "Alerts: a finance report did not load ({Type})", typeof(T).Name);
            return null;
        }
    }
}

/// <summary>The finance answers as the records that the alert rules read (<c>FinanceModels.cs</c>).</summary>
internal static class FinanceMapping
{
    /// <summary>All the active budgets (finance's own page limit).</summary>
    public static BudgetFilterDto AllActiveBudgets() => new() { Status = Status.Active, Page = 1, PageSize = 1000 };

    public static BudgetPage Budgets(global::Hestia.Modules.Finance.Contracts.PaginatedList<global::Hestia.Modules.Finance.Contracts.BudgetOutputDto> page) => new()
    {
        Items = page.Items.Select(b => new Budget(b.Id, b.Name, b.PercentageUsed, b.TotalAmount, b.TotalRemaining)).ToList()
    };

    public static RecurringReport Recurring(global::Hestia.Modules.Finance.Contracts.RecurringReport report) => new()
    {
        Payments = report.Payments.Select(p => new RecurringPayment(
            p.Name,
            p.Status.ToString(),
            p.PriceChange is null ? null : new PriceChange(p.PriceChange.From, p.PriceChange.To, p.PriceChange.Since))).ToList()
    };

    public static Account Account(global::Hestia.Modules.Finance.Contracts.AccountOutputDto a) => new(
        a.Id, a.Name, a.Format.ToString(), a.LastTransactionDate, a.LastImportedAt,
        a.Balance is null ? null : new AccountBalance(a.Balance.Date, a.Balance.Amount));

    public static GicInsurance Insurance(GicInsuranceReport report) => new()
    {
        OverLimit = report.Groups.Where(g => g.OverLimit > 0m)
            .Select(g => new GicInsuranceGroup(g.Issuer, g.Plan.ToString(), g.MaturityValue, g.OverLimit)).ToList()
    };

    public static GicLadder Gics(GicLadderReport report) => new()
    {
        Rungs = report.Rungs.Select(g => new Gic(g.Id, g.Issuer, g.Status.ToString(), g.MaturityDate, g.DaysToMaturity, g.MaturityValue,
            g.RenewedToId is not null)).ToList()
    };
}
