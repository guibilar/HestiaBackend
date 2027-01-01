using Hestia.Modules.Alerts.Contracts;

namespace Hestia.Modules.Alerts.Application.Finance;

/// <summary>
/// The finance (Money) "Needs attention" rules, from the finance reports (T15). The clients show the alerts and
/// have no rules of their own. A report that did not load is null: its rules give nothing, and their keys stay as
/// they are (the result does not cover them).
/// </summary>
public static class FinanceAlertRules
{
    public const string Module = "Money";

    /// <summary>More days than this without a statement import is worth a mention.</summary>
    public const int ImportReminderDays = 7;

    /// <summary>Price changes this recent are worth a mention.</summary>
    public const int PriceChangeDays = 45;

    /// <summary>A GIC that matures in this many days or fewer is worth a mention: time to compare rates.</summary>
    public const int GicMaturingDays = 30;

    /// <summary>In this many days or fewer, the mention is a warning.</summary>
    public const int GicMaturingSoonDays = 7;

    public const string BudgetsLink = "/money/budgets";
    /// <summary>The Transactions page with the statement import open (T57).</summary>
    public const string TransactionsImportLink = "/money/transactions#import";

    /// <summary>
    /// The Transactions page with the statement import open and this account selected (T63). The clients read
    /// <c>importAccount</c> with the fragment; an old client ignores it and opens the import with no account.
    /// </summary>
    public static string TransactionsImportLinkFor(Guid accountId) =>
        $"/money/transactions?importAccount={accountId:D}#import";
    public const string SubscriptionsLink = "/money/subscriptions";
    public const string UnsortedLink = "/money/rules#unsorted";
    public const string InvestmentsLink = "/money/investments";

    // The key prefixes of each rule: what a check covers when the report of the rule loaded.
    public const string BudgetOverPrefix = "money.budget-over.";
    public const string BudgetWarningPrefix = "money.budget-warning.";
    public const string NotImportedKey = "money.statements-not-imported";
    public const string BehindPrefix = "money.statements-behind.";
    public const string PriceChangedPrefix = "money.price-changed.";
    public const string UnsortedKey = "money.unsorted";
    public const string GicMaturingPrefix = "money.gic-maturing.";
    public const string GicInsurancePrefix = "money.gic-insurance.";

    /// <summary>The sort key of a budget alert that an event raised: after the budgets that a check found, until the next check.</summary>
    public const string EventBudgetSortKey = "1|9999";

    /// <summary>The sort key of a budget warning that an event raised: after all budgets over their limit (T71).</summary>
    public const string EventBudgetWarningSortKey = "1|w9999";

    /// <summary>The spending (in percent of the limit) from which a budget is "nearly used up" (T71, the same as finance).</summary>
    public const decimal WarningPercent = 80;

    /// <summary>Everything that the rules read. Null: that report did not load.</summary>
    public sealed record Inputs(
        BudgetPage? Budgets,
        UncategorisedReport? Uncategorised,
        RecurringReport? Recurring,
        IReadOnlyList<Account>? Accounts,
        GicLadder? Gics = null,
        GicInsurance? Insurance = null);

    /// <summary>The alerts, and the keys that the loaded reports cover.</summary>
    public static AlertCheckResult Check(Inputs inputs, DateOnly today, TimeZoneInfo timeZone)
    {
        var covered = new List<string>();
        if (inputs.Budgets is not null)
        {
            covered.Add(BudgetOverPrefix);
            covered.Add(BudgetWarningPrefix);
        }
        if (inputs.Accounts is not null)
        {
            covered.Add(NotImportedKey);
            covered.Add(BehindPrefix);
        }
        if (inputs.Recurring is not null)
        {
            covered.Add(PriceChangedPrefix);
        }
        if (inputs.Uncategorised is not null)
        {
            covered.Add(UnsortedKey);
        }
        if (inputs.Gics is not null)
        {
            covered.Add(GicMaturingPrefix);
        }
        if (inputs.Insurance is not null)
        {
            covered.Add(GicInsurancePrefix);
        }
        var complete = inputs.Budgets is not null && inputs.Accounts is not null && inputs.Recurring is not null &&
                       inputs.Uncategorised is not null && inputs.Gics is not null && inputs.Insurance is not null;
        return new AlertCheckResult(Alerts(inputs, today, timeZone).ToList(), covered, complete);
    }

    /// <summary>
    /// What needs a look, most pressing first (the sort keys keep this order); empty when all is well. A report that did
    /// not load adds nothing.
    /// </summary>
    public static IEnumerable<AlertCandidate> Alerts(Inputs inputs, DateOnly today, TimeZoneInfo timeZone)
    {
        var index = 0;
        foreach (var budget in (inputs.Budgets?.Items ?? new List<Budget>()).Where(IsOver))
        {
            yield return BudgetOver(budget.Id, budget.Name, budget.PercentageUsed, $"1|{index++:D4}");
        }
        index = 0;
        foreach (var budget in (inputs.Budgets?.Items ?? new List<Budget>()).Where(IsNearlyUsedUp))
        {
            yield return BudgetWarning(budget.Id, budget.Name, budget.PercentageUsed, budget.TotalRemaining, $"1|w{index++:D4}");
        }

        var accounts = inputs.Accounts ?? Array.Empty<Account>();
        if (LastImportDay(accounts, timeZone) is { } last)
        {
            var days = today.DayNumber - last.DayNumber;
            if (days > ImportReminderDays)
            {
                yield return Alert(NotImportedKey, "statements-not-imported", "No recent import",
                    "No statements imported in {days} days",
                    new Dictionary<string, AlertValue> { ["days"] = AlertValue.Count(days) },
                    AlertSeverity.Warning, TransactionsImportLink, "2");
            }
        }

        index = 0;
        foreach (var account in AccountsBehind(accounts, today))
        {
            yield return Alert($"{BehindPrefix}{account.Id}", "statements-behind", "Statement to import",
                "{account}: statements reach {reach}. Import last month's",
                new Dictionary<string, AlertValue>
                {
                    ["account"] = AlertValue.Plain(account.Name),
                    ["reach"] = AlertValue.Day(StatementsReach(account)!.Value)
                },
                AlertSeverity.Warning, TransactionsImportLinkFor(account.Id), $"3|{index++:D4}");
        }

        index = 0;
        foreach (var payment in inputs.Recurring?.Payments ?? new List<RecurringPayment>())
        {
            if (payment.PriceChange is not { } change || payment.Status == "Stopped" ||
                today.DayNumber - Day(change.Since).DayNumber > PriceChangeDays)
            {
                continue;
            }
            yield return Alert($"{PriceChangedPrefix}{payment.Name}", "price-changed", "Price change",
                change.To > change.From ? "{payment} went up from {from} to {to}" : "{payment} went down from {from} to {to}",
                new Dictionary<string, AlertValue>
                {
                    ["payment"] = AlertValue.Plain(payment.Name),
                    ["from"] = AlertValue.Money(change.From),
                    ["to"] = AlertValue.Money(change.To),
                    // Not in the text: with it, the next price change of a dismissed alert shows (AlertDismissal.HasNews).
                    ["since"] = AlertValue.Day(Day(change.Since))
                },
                AlertSeverity.Warning, SubscriptionsLink, $"4|{index++:D4}");
        }

        if (inputs.Uncategorised is { TransactionCount: > 0 and var unsorted })
        {
            yield return Alert(UnsortedKey, "unsorted", "Unsorted transactions",
                unsorted == 1
                    ? "{count} transaction is in Other because no rule names its merchant"
                    : "{count} transactions are in Other because no rule names their merchants",
                new Dictionary<string, AlertValue> { ["count"] = AlertValue.Count(unsorted) },
                AlertSeverity.Warning, UnsortedLink, "5");
        }

        // The ladder is by maturity date: the first to mature comes first.
        index = 0;
        foreach (var gic in (inputs.Gics?.Rungs ?? new List<Gic>()).Where(IsMaturing))
        {
            yield return Alert($"{GicMaturingPrefix}{gic.Id}", "gic-maturing", "GIC matures soon",
                gic.DaysToMaturity == 1
                    ? "{issuer} matures tomorrow and pays {amount}"
                    : "{issuer} matures on {date} and pays {amount}",
                new Dictionary<string, AlertValue>
                {
                    ["issuer"] = AlertValue.Plain(gic.Issuer),
                    ["date"] = AlertValue.Day(gic.MaturityDate),
                    ["amount"] = AlertValue.Money(gic.MaturityValue)
                },
                gic.DaysToMaturity <= GicMaturingSoonDays ? AlertSeverity.Warning : AlertSeverity.Neutral,
                InvestmentsLink, $"6|{index++:D4}");
        }

        // One alert for each issuer and plan above the CDIC limit, the most over first (the order of the report).
        index = 0;
        foreach (var group in inputs.Insurance?.OverLimit ?? [])
        {
            yield return Alert($"{GicInsurancePrefix}{group.Plan.ToLowerInvariant()}.{InsuranceKey(group.Issuer)}", "gic-insurance",
                "Over the CDIC limit",
                group.Plan == "None"
                    ? "Your {issuer} GICs pay {amount} at maturity: {over} above the CDIC limit"
                    : "Your {issuer} GICs in your {plan} pay {amount} at maturity: {over} above the CDIC limit",
                new Dictionary<string, AlertValue>
                {
                    ["issuer"] = AlertValue.Plain(group.Issuer),
                    ["plan"] = AlertValue.Plain(PlanName(group.Plan)),
                    ["amount"] = AlertValue.Money(group.MaturityValue),
                    ["over"] = AlertValue.Money(group.OverLimit)
                },
                AlertSeverity.Warning, InvestmentsLink, $"7|{index++:D4}");
        }
    }

    /// <summary>"EQ  Bank" is "eq-bank": the same issuer, as the report groups it, has the same key.</summary>
    public static string InsuranceKey(string issuer) =>
        string.Join('-', issuer.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static string PlanName(string plan) => plan switch
    {
        "Tfsa" => "TFSA",
        "Rrsp" => "RRSP",
        "Fhsa" => "FHSA",
        _ => plan,
    };

    /// <summary>
    /// A GIC that is held (not one that is not bought yet), matures in <see cref="GicMaturingDays"/> days or fewer, and has
    /// no renewal: with a renewal the decision is made.
    /// </summary>
    public static bool IsMaturing(Gic gic) => gic is { Status: "Active", Renewed: false } && gic.DaysToMaturity <= GicMaturingDays;

    /// <summary>A budget at or over its limit. The checks and the <c>BudgetLimitReached</c> event make the same alert.</summary>
    public static AlertCandidate BudgetOver(Guid budgetId, string name, decimal percentageUsed, string sortKey) =>
        Alert($"{BudgetOverPrefix}{budgetId}", "budget-over", "Budget over its limit",
            "{budget} is over its limit ({used} used)",
            new Dictionary<string, AlertValue>
            {
                ["budget"] = AlertValue.Plain(name),
                ["used"] = AlertValue.Percent(Math.Round(percentageUsed, MidpointRounding.AwayFromZero))
            },
            AlertSeverity.Bad, BudgetsLink, sortKey);

    /// <summary>
    /// A budget at 80 % or more of its limit, but not at the limit yet (T71). It replaces the local "Budget warnings"
    /// rule of the Android app. The key has no period: a new period with less spending removes the alert at the next
    /// check, and a new crossing raises it again.
    /// </summary>
    public static AlertCandidate BudgetWarning(Guid budgetId, string name, decimal percentageUsed, decimal remaining,
        string sortKey) =>
        Alert($"{BudgetWarningPrefix}{budgetId}", "budget-warning", "Budget nearly used up",
            "{budget} is nearly used up ({used} used, {left} left)",
            new Dictionary<string, AlertValue>
            {
                ["budget"] = AlertValue.Plain(name),
                ["used"] = AlertValue.Percent(Math.Round(percentageUsed, MidpointRounding.AwayFromZero)),
                ["left"] = AlertValue.Money(remaining)
            },
            AlertSeverity.Warning, BudgetsLink, sortKey);

    public static bool IsOver(Budget budget) => budget.PercentageUsed >= 100;

    /// <summary>At 80 % or more and under 100 %, with a limit (a budget of zero has no warning).</summary>
    public static bool IsNearlyUsedUp(Budget budget) =>
        budget.TotalAmount > 0 && budget.PercentageUsed >= WarningPercent && !IsOver(budget);

    /// <summary>
    /// The day an account's imported statements reach: its latest transaction or its latest balance (Wealthsimple
    /// statements record one for their last day, even in a month without activity). Null when it has neither.
    /// </summary>
    public static DateOnly? StatementsReach(Account account)
    {
        DateOnly?[] days = [account.LastTransactionDate is { } t ? Day(t) : null, account.Balance is { } b ? Day(b.Date) : null];
        return days.Max();
    }

    /// <summary>
    /// Accounts whose statements stop before last month began: last month's statement is out and not imported yet.
    /// Accounts added by hand, and ones that nothing was ever imported into, are left alone.
    /// </summary>
    public static IEnumerable<Account> AccountsBehind(IEnumerable<Account> accounts, DateOnly today)
    {
        var lastMonthStart = new DateOnly(today.Year, today.Month, 1).AddMonths(-1);
        return accounts.Where(account => !IsManual(account) && StatementsReach(account) < lastMonthStart);
    }

    /// <summary>
    /// The local day that statements were last imported: the latest import into an account that takes statements or,
    /// for accounts imported into before imports were recorded, the latest transaction's day. Null when never.
    /// </summary>
    public static DateOnly? LastImportDay(IEnumerable<Account> accounts, TimeZoneInfo timeZone)
    {
        var importable = accounts.Where(account => !IsManual(account)).ToList();
        var imported = importable
            .Where(account => account.LastImportedAt is not null)
            .Select(account => LocalDay(account.LastImportedAt!.Value, timeZone))
            .ToList();
        if (imported.Count > 0)
        {
            return imported.Max();
        }
        // Transaction dates are calendar days at midnight UTC: the same day here.
        var transactions = importable
            .Where(account => account.LastTransactionDate is not null)
            .Select(account => Day(account.LastTransactionDate!.Value))
            .ToList();
        return transactions.Count > 0 ? transactions.Max() : null;
    }

    private static bool IsManual(Account account) => string.Equals(account.Format, "Manual", StringComparison.OrdinalIgnoreCase);

    /// <summary>A finance calendar day (midnight UTC) as a date.</summary>
    public static DateOnly Day(DateTime value) => DateOnly.FromDateTime(value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value);

    /// <summary>A finance moment (UTC) as a day in <paramref name="timeZone"/>.</summary>
    public static DateOnly LocalDay(DateTime value, TimeZoneInfo timeZone)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            _ => value
        };
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone));
    }

    private static AlertCandidate Alert(string key, string kind, string title, string text,
        IReadOnlyDictionary<string, AlertValue> values, AlertSeverity severity, string link, string sortKey) =>
        new(key, kind, title, text, values, severity, link, sortKey);
}
