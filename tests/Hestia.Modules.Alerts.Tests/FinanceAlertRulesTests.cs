using Hestia.Modules.Alerts.Application.Finance;
using Hestia.Modules.Alerts.Contracts;

namespace Hestia.Modules.Alerts.Tests;

/// <summary>
/// The finance "Needs attention" rules, case by case (T15: moved from the Today finance card tests, with the same cases).
/// The cases come from the web dashboard tests (attention.spec.ts) and the Android AttentionTest, so the three places
/// give the same answer.
/// </summary>
public sealed class FinanceAlertRulesTests
{
    private static readonly DateOnly September5 = new(2026, 9, 5);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static Account NewAccount(string name, string format = "Cibc", string? last = null, string? balanceDate = null,
        string? importedAt = null) =>
        new(Guid.NewGuid(), name, format,
            last is null ? null : Utc(last),
            importedAt is null ? null : Utc(importedAt),
            balanceDate is null ? null : new AccountBalance(Utc(balanceDate), 100m));

    private static DateTime Utc(string value) => DateTime.Parse(value, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

    private static FinanceAlertRules.Inputs Inputs(BudgetPage? budgets = null, UncategorisedReport? unsorted = null,
        RecurringReport? recurring = null, IReadOnlyList<Account>? accounts = null, GicLadder? gics = null,
        GicInsurance? insurance = null) =>
        new(budgets, unsorted, recurring, accounts, gics, insurance);

    [Fact]
    public void AccountsBehind_StopBeforeLastMonth_ByTransactionsOrBalances()
    {
        var accounts = new[]
        {
            NewAccount("TFSA", "Wealthsimple", "2026-06-16T00:00:00Z", "2026-06-30T00:00:00Z"),
            // A quiet month still brings a balance for its last day.
            NewAccount("RRSP", "Wealthsimple", "2026-03-02T00:00:00Z", "2026-08-31T00:00:00Z"),
            NewAccount("Chequing", "Cibc", "2026-09-02T00:00:00Z"),
            NewAccount("Cash", "Manual", "2026-01-02T00:00:00Z"),
            NewAccount("Unused")
        };

        Assert.Equal(new[] { "TFSA" }, FinanceAlertRules.AccountsBehind(accounts, September5).Select(a => a.Name));
        Assert.Equal(new DateOnly(2026, 6, 30), FinanceAlertRules.StatementsReach(accounts[0]));
    }

    [Fact]
    public void Alerts_ListBudgetsOver_StatementsBehind_RecentPriceChanges_AndUnsorted()
    {
        RecurringPayment Payment(string name, string since, string status = "Active") =>
            new(name, status, new PriceChange(16.49m, 18.99m, Utc(since)));

        var items = FinanceAlertRules.Alerts(
            Inputs(
                budgets: new BudgetPage { Items = [new Budget(Guid.NewGuid(), "Groceries", 120m)] },
                unsorted: new UncategorisedReport(1),
                recurring: new RecurringReport
                {
                    Payments =
                    [
                        Payment("NETFLIX", "2026-08-20T00:00:00Z"),
                        Payment("OLD GYM", "2026-03-20T00:00:00Z"),
                        Payment("STOPPED", "2026-08-25T00:00:00Z", "Stopped")
                    ]
                },
                accounts: [NewAccount("TFSA", "Wealthsimple", balanceDate: "2026-06-30T00:00:00Z")]),
            September5, Toronto).ToList();

        Assert.Equal(
            new[]
            {
                ("budget-over", "{budget} is over its limit ({used} used)"),
                ("statements-behind", "{account}: statements reach {reach}. Import last month's"),
                ("price-changed", "{payment} went up from {from} to {to}"),
                ("unsorted", "{count} transaction is in Other because no rule names its merchant")
            },
            items.Select(item => (item.Kind, item.Text)));
        Assert.All(items, item => Assert.StartsWith("money.", item.Key));
        Assert.Equal(AlertValue.Percent(120m), items[0].Values["used"]);
        Assert.Equal(AlertSeverity.Bad, items[0].Severity);
        Assert.Equal(AlertValue.Day(new DateOnly(2026, 6, 30)), items[1].Values["reach"]);
        Assert.StartsWith("/money/transactions?importAccount=", items[1].Link);
        // The sort keys keep the order of the rules on Today.
        Assert.Equal(items.Select(item => item.SortKey).Order(StringComparer.Ordinal), items.Select(item => item.SortKey));
    }

    [Fact]
    public void BudgetWarnings_From80Percent_UnderTheLimit_AfterTheBudgetsOver()
    {
        var items = FinanceAlertRules.Alerts(
            Inputs(budgets: new BudgetPage
            {
                Items =
                [
                    new Budget(Guid.NewGuid(), "Fuel", 79.9m, 200m, 40.2m),
                    new Budget(Guid.NewGuid(), "Groceries", 84m, 150m, 24m),
                    new Budget(Guid.NewGuid(), "Dining", 100m, 500m, 0m),
                    new Budget(Guid.NewGuid(), "Empty", 90m, 0m, 0m)
                ]
            }),
            September5, Toronto).ToList();

        Assert.Equal(new[] { ("budget-over", "Dining"), ("budget-warning", "Groceries") },
            items.Select(item => (item.Kind, item.Values["budget"].Text!)));
        var warning = items[1];
        Assert.Equal((AlertValue.Percent(84m), AlertValue.Money(24m), AlertSeverity.Warning),
            (warning.Values["used"], warning.Values["left"], warning.Severity));
        Assert.StartsWith("money.budget-warning.", warning.Key);
        Assert.Equal(items.Select(item => item.SortKey).Order(StringComparer.Ordinal), items.Select(item => item.SortKey));
    }

    [Fact]
    public void Alerts_SayWhenNothingWasImportedForMoreThanAWeek()
    {
        var accounts = new[] { NewAccount("Chequing", "Cibc", "2026-08-26T00:00:00Z", importedAt: "2026-08-27T15:00:00Z") };

        var items = FinanceAlertRules.Alerts(Inputs(accounts: accounts), September5, Toronto).ToList();

        var item = Assert.Single(items);
        Assert.Equal(("money.statements-not-imported", "No statements imported in {days} days"), (item.Key, item.Text));
        Assert.Equal(AlertValue.Count(9), item.Values["days"]);
        Assert.Equal("/money/transactions#import", item.Link);
        Assert.Empty(FinanceAlertRules.Alerts(Inputs(accounts: accounts), new DateOnly(2026, 9, 3), Toronto));
    }

    [Fact]
    public void StatementsBehind_LinksToTheImport_WithTheAccountSelected()
    {
        var id = Guid.Parse("0199a1a1-0000-7000-8000-0000000000ab");
        var account = NewAccount("TFSA", "Wealthsimple", balanceDate: "2026-06-30T00:00:00Z") with { Id = id };

        var item = Assert.Single(FinanceAlertRules.Alerts(Inputs(accounts: [account]), September5, Toronto));

        // T63: the clients open the import with this account. "No recent import" keeps the plain import link.
        Assert.Equal($"money.statements-behind.{id}", item.Key);
        Assert.Equal("/money/transactions?importAccount=0199a1a1-0000-7000-8000-0000000000ab#import", item.Link);
        Assert.Equal("/money/transactions#import", FinanceAlertRules.TransactionsImportLink);
    }

    [Fact]
    public void LastImportDay_IsTheLocalDay_OfTheImport()
    {
        // 01:30 UTC on August 28th is still August 27th in Toronto.
        var accounts = new[] { NewAccount("Chequing", importedAt: "2026-08-28T01:30:00Z") };

        Assert.Equal(new DateOnly(2026, 8, 27), FinanceAlertRules.LastImportDay(accounts, Toronto));
    }

    [Fact]
    public void Alerts_ManyUnsorted_UseThePlural_AndNothingIsAnEmptyList()
    {
        var item = Assert.Single(FinanceAlertRules.Alerts(Inputs(unsorted: new UncategorisedReport(3)), September5, Toronto));
        Assert.Equal("{count} transactions are in Other because no rule names their merchants", item.Text);

        Assert.Empty(FinanceAlertRules.Alerts(Inputs(), September5, Toronto));
    }

    [Fact]
    public void Check_CoversOnlyTheRulesWhoseReportLoaded()
    {
        var all = FinanceAlertRules.Check(
            Inputs(new BudgetPage(), new UncategorisedReport(0), new RecurringReport(), [], new GicLadder(), new GicInsurance()), September5, Toronto);
        Assert.True(all.Complete);
        Assert.Equal(
            new[] { "money.budget-over.", "money.budget-warning.", "money.statements-not-imported", "money.statements-behind.", "money.price-changed.", "money.unsorted", "money.gic-maturing.", "money.gic-insurance." },
            all.Covered);

        var noAccounts = FinanceAlertRules.Check(
            Inputs(new BudgetPage(), new UncategorisedReport(0), new RecurringReport()), September5, Toronto);
        Assert.False(noAccounts.Complete);
        Assert.DoesNotContain(noAccounts.Covered, prefix => prefix.StartsWith("money.statements", StringComparison.Ordinal));
    }

    [Fact]
    public void GicsThatMatureInThirtyDays_AreMentioned_AndInSevenDaysAsAWarning()
    {
        Gic NewGic(string issuer, int days, string status = "Active") =>
            new(Guid.NewGuid(), issuer, status, September5.AddDays(days), days, 10_500m);
        var ladder = new GicLadder
        {
            Rungs = [NewGic("Tomorrow", 1), NewGic("Week", 7), NewGic("Month", 30), NewGic("Later", 31), NewGic("Not bought", 20, "Upcoming"),
                NewGic("Renewed", 3) with { Renewed = true }]
        };

        var result = FinanceAlertRules.Check(Inputs(gics: ladder), September5, Toronto);

        Assert.Equal(
        [
            ("Tomorrow", "{issuer} matures tomorrow and pays {amount}", AlertSeverity.Warning, "6|0000"),
            ("Week", "{issuer} matures on {date} and pays {amount}", AlertSeverity.Warning, "6|0001"),
            ("Month", "{issuer} matures on {date} and pays {amount}", AlertSeverity.Neutral, "6|0002"),
        ], result.Alerts.Select(a => (a.Values["issuer"].Text!, a.Text, a.Severity, a.SortKey)));
        var week = result.Alerts[1];
        Assert.Equal(($"money.gic-maturing.{ladder.Rungs[1].Id}", "gic-maturing", "GIC matures soon", "/money/investments"),
            (week.Key, week.Kind, week.Title, week.Link));
        Assert.Equal((AlertValue.Day(September5.AddDays(7)), AlertValue.Money(10_500m)), (week.Values["date"], week.Values["amount"]));
        // Only the ladder loaded: the check covers its keys, and is not complete.
        Assert.Equal(["money.gic-maturing."], result.Covered);
        Assert.False(result.Complete);
    }

    [Fact]
    public void GicsAboveTheCdicLimit_RaiseAWarning_ForEachIssuerAndPlan()
    {
        var insurance = new GicInsurance
        {
            OverLimit =
            [
                new GicInsuranceGroup("EQ  Bank", "None", 130_000m, 30_000m),
                new GicInsuranceGroup("Oaken", "Tfsa", 100_000.01m, 0.01m),
            ]
        };

        var result = FinanceAlertRules.Check(Inputs(insurance: insurance), September5, Toronto);

        Assert.Equal(
        [
            ("money.gic-insurance.none.eq-bank", "Your {issuer} GICs pay {amount} at maturity: {over} above the CDIC limit", "7|0000"),
            ("money.gic-insurance.tfsa.oaken", "Your {issuer} GICs in your {plan} pay {amount} at maturity: {over} above the CDIC limit", "7|0001"),
        ], result.Alerts.Select(a => (a.Key, a.Text, a.SortKey)));
        Assert.All(result.Alerts, a => Assert.Equal(("gic-insurance", "Over the CDIC limit", AlertSeverity.Warning, "/money/investments"),
            (a.Kind, a.Title, a.Severity, a.Link)));
        var tfsa = result.Alerts[1];
        Assert.Equal((AlertValue.Plain("Oaken"), AlertValue.Plain("TFSA"), AlertValue.Money(100_000.01m), AlertValue.Money(0.01m)),
            (tfsa.Values["issuer"], tfsa.Values["plan"], tfsa.Values["amount"], tfsa.Values["over"]));
        Assert.Equal(["money.gic-insurance."], result.Covered);
        // Within the limit: no alert, and the prefix is still covered, so an old alert goes.
        var within = FinanceAlertRules.Check(Inputs(insurance: new GicInsurance()), September5, Toronto);
        Assert.Empty(within.Alerts);
        Assert.Equal(["money.gic-insurance."], within.Covered);
    }
}
