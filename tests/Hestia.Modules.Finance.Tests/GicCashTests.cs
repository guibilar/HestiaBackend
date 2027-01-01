using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>
/// The money of a GIC in its cash account: the rows that Finance adds (purchase, interest, maturity), and the statement
/// rows that are the same money.
/// </summary>
public class GicCashTests
{
    private const string Gics = "/api/Gics";
    private static readonly Guid Chequing = TestAccounts.Id(AccountType.Chequing);

    /// <summary>Today is October 15th, 2026 in the reporting time zone.</summary>
    private static FinanceApiFactory FactoryOnOctober15() => new(services =>
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.Parse("2026-10-15T16:00:00Z")))));

    private static async Task<Guid> HoldingAccountAsync(HttpClient client, string name = "Brokerage")
    {
        var response = await client.PostAsJsonAsync("/api/Accounts",
            new { name, type = AccountType.Investment, format = StatementFormat.Manual }, FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadAsync<AccountOutputDto>()).Id;
    }

    private static object Gic(Guid accountId, decimal principal, decimal rate, string start, string maturity, GicInterest interest,
        Guid? cashAccountId, string issuer = "EQ Bank") =>
        new { accountId, issuer, principal, rate, startDate = start, maturityDate = maturity, interest, cashAccountId };

    private static async Task<GicOutputDto> AddAsync(HttpClient client, object gic, string url = Gics)
    {
        var response = await client.PostAsJsonAsync(url, gic, FinanceApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<GicOutputDto>();
    }

    /// <summary>The rows about a GIC, hidden ones too: (event, date, signed amount, flow, hidden), by date and event.</summary>
    private static Task<List<(string? Event, string Date, decimal Amount, Flow Flow, bool Hidden)>> RowsAsync(FinanceApiFactory factory) =>
        factory.QueryAsync(async db => (await db.Transactions.IgnoreQueryFilters().Where(t => t.GicId != null).ToListAsync())
            .Where(t => t.Hash.StartsWith(GicCash.HashPrefix))
            .OrderBy(t => t.Date).ThenBy(t => t.GicEvent)
            .Select(t => (t.GicEvent, t.Date.ToString("yyyy-MM-dd"),
                t.TransactionType == TransactionType.Credit ? t.Amount : -t.Amount, t.Flow, t.Hidden))
            .ToList());

    private static Task<Transaction> StatementRowAsync(FinanceApiFactory factory, string description) =>
        factory.QueryAsync(db => db.Transactions.IgnoreQueryFilters().SingleAsync(t => t.Description == description));

    [Fact]
    public async Task AGicWithACashAccount_HasItsPurchaseAndItsInterestUpToToday()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);

        // 10,000 at 6% paid monthly from July 1st: 50 on the first of each month, the last on the maturity date.
        var gic = await AddAsync(client, Gic(holding, 10_000m, 6m, "2026-07-01", "2027-07-01", GicInterest.PaidMonthly, Chequing));

        Assert.Equal((Chequing, "Chequing"), (gic.CashAccountId!.Value, gic.CashAccountName));
        Assert.Equal(
            [
                ("purchase", "2026-07-01", -10_000m, Flow.Transfer, false),
                ("interest-20260801", "2026-08-01", 50m, Flow.Income, false),
                ("interest-20260901", "2026-09-01", 50m, Flow.Income, false),
                ("interest-20261001", "2026-10-01", 50m, Flow.Income, false),
            ],
            await RowsAsync(factory));
        var list = await (await client.PostAsJsonAsync("/api/Transaction/Filter", new { accountId = Chequing, pageSize = 50 }, FinanceApiFactory.Json))
            .ReadAsync<PaginatedList<TransactionOutputDto>>();
        var purchase = Assert.Single(list.Items, t => t.Description == "GIC purchase · EQ Bank");
        Assert.Equal(gic.Id, purchase.GicId);
        Assert.True(purchase.FlowLocked);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AGicBoughtFromSavings_LowersTheSavings_AndIsInvestedOnce(bool onTheStatementOfTheHolder)
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        if (onTheStatementOfTheHolder)
        {
            var deposit = await client.PostAsJsonAsync("/api/Transaction", new
            {
                date = "2026-07-02", description = "Deposit", amount = 10_000m, transactionType = TransactionType.Credit, accountId = holding,
            }, FinanceApiFactory.Json);
            Assert.Equal(HttpStatusCode.Created, deposit.StatusCode);
        }
        await AddAsync(client, Gic(holding, 10_000m, 6m, "2026-07-01", "2026-09-01", GicInterest.Simple, TestAccounts.Id(AccountType.Savings)));

        var months = (await (await client.GetAsync("/api/Reports/cash-flow")).ReadAsync<CashFlowReport>()).Months;

        var july = months.Single(m => m.Month == "Jul 2026");
        Assert.Equal((-10_000m, 10_000m), (july.SavingsChange, july.Invested));
        // The maturity: the principal comes back out of the investments, and the interest is income in the savings.
        var september = months.Single(m => m.Month == "Sep 2026");
        Assert.Equal(-10_000m, september.Invested);
        Assert.Equal(10_000m + september.Income, september.SavingsChange);
        Assert.True(september.Income > 0m);
    }

    [Fact]
    public async Task AMaturedGic_HasItsPrincipalAndInterestBack_AndWithoutACashAccountNoRows()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var input = Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, Chequing);
        var gic = await AddAsync(client, input);

        Assert.Equal(
            [
                ("purchase", "2025-01-01", -10_000m, Flow.Transfer, false),
                ("maturity", "2026-01-01", 10_000m, Flow.Transfer, false),
                ("maturity-interest", "2026-01-01", 500m, Flow.Income, false),
            ],
            await RowsAsync(factory));

        // A GIC that starts later has no rows until its day; a GIC without a cash account has none.
        var later = Gic(holding, 10_000m, 5m, "2026-11-01", "2027-11-01", GicInterest.CompoundAnnually, Chequing);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", later, FinanceApiFactory.Json)).StatusCode);
        Assert.Empty(await RowsAsync(factory));
        var none = Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, cashAccountId: null);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", none, FinanceApiFactory.Json)).StatusCode);
        Assert.Empty(await RowsAsync(factory));
    }

    [Fact]
    public async Task AStatementRow_ForTheSameMoney_IsHidden_AndComesBackWhenTheGicIsDeleted()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var gic = await AddAsync(client, Gic(holding, 10_000m, 5m, "2026-07-01", "2027-07-01", GicInterest.CompoundAnnually, Chequing));

        // The bank shows the purchase two days later; another row of the same amount is 9 days away.
        const string csv = """
            2026-07-03,EQ BANK GIC 123,10000.00,
            2026-07-10,TRANSFER TO TFSA,10000.00,
            """;
        var import = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "Chequing"))).ReadAsync<ImportResultDto>();
        var again = await (await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "Chequing"))).ReadAsync<ImportResultDto>();

        Assert.Equal((2, 2, 1), (import.Read, import.Added, import.GicPayments));
        Assert.Equal((0, 2, 0), (again.Added, again.Skipped, again.GicPayments));
        Assert.Equal([("purchase", "2026-07-03", -10_000m, Flow.Transfer, false)], await RowsAsync(factory));
        var bank = await StatementRowAsync(factory, "EQ BANK GIC 123");
        Assert.True(bank.Hidden);
        Assert.Equal((gic.Id, "purchase"), (bank.GicId!.Value, bank.GicEvent));
        Assert.False((await StatementRowAsync(factory, "TRANSFER TO TFSA")).Hidden);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{gic.Id}")).StatusCode);

        Assert.Empty(await RowsAsync(factory));
        bank = await StatementRowAsync(factory, "EQ BANK GIC 123");
        Assert.False(bank.Hidden);
        Assert.Null(bank.GicId);
    }

    [Fact]
    public async Task AStatementRowFirst_IsHidden_WhenTheGicGetsItsCashAccount_AndTheMaturityMatchesOneRow()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        // The bank pays principal and interest in one row.
        const string csv = """
            2026-01-02,GIC MATURITY,,10500.00
            2025-01-01,GIC PURCHASE,10000.00,
            """;
        await client.PostAsync("/api/Transaction/Import", ImportTests.Statement(csv, "Chequing"));

        await AddAsync(client, Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, Chequing));

        Assert.Equal(
            [
                ("purchase", "2025-01-01", -10_000m, Flow.Transfer, false),
                ("maturity", "2026-01-02", 10_000m, Flow.Transfer, false),
                ("maturity-interest", "2026-01-02", 500m, Flow.Income, false),
            ],
            await RowsAsync(factory));
        Assert.True((await StatementRowAsync(factory, "GIC MATURITY")).Hidden);
        Assert.True((await StatementRowAsync(factory, "GIC PURCHASE")).Hidden);
    }

    [Fact]
    public async Task ARestoredStatementRow_StaysWithTheGicRow_AndADeletedGicRowDoesNotComeBack()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        await client.PostAsync("/api/Transaction/Import", ImportTests.Statement("2026-07-01,EQ BANK GIC,10000.00,", "Chequing"));
        var input = Gic(holding, 10_000m, 5m, "2026-07-01", "2027-07-01", GicInterest.PaidMonthly, Chequing);
        var gic = await AddAsync(client, input);
        var bank = await StatementRowAsync(factory, "EQ BANK GIC");
        Assert.True(bank.Hidden);
        var interest = await factory.QueryAsync(db => db.Transactions.FirstAsync(t => t.GicEvent == "interest-20260801"));

        // A person keeps the statement row, and deletes an interest row.
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/Transaction/{bank.Id}/Restore", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/Transaction/{interest.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", input, FinanceApiFactory.Json)).StatusCode);

        Assert.False((await StatementRowAsync(factory, "EQ BANK GIC")).Hidden);
        var rows = await RowsAsync(factory);
        Assert.Contains(("interest-20260801", "2026-08-01", 41.67m, Flow.Income, true), rows);
        Assert.Contains(("purchase", "2026-07-01", -10_000m, Flow.Transfer, false), rows);
    }

    [Fact]
    public async Task AStatementRow_ComesBack_WhenThePaymentNoLongerFitsIt()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        await client.PostAsync("/api/Transaction/Import", ImportTests.Statement("2026-07-03,EQ BANK GIC,10000.00,", "Chequing"));
        var gic = await AddAsync(client, Gic(holding, 10_000m, 5m, "2026-07-01", "2027-07-01", GicInterest.CompoundAnnually, Chequing));
        Assert.True((await StatementRowAsync(factory, "EQ BANK GIC")).Hidden);

        // The principal was 12,000 after all: the statement row is other money.
        var bigger = Gic(holding, 12_000m, 5m, "2026-07-01", "2027-07-01", GicInterest.CompoundAnnually, Chequing);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", bigger, FinanceApiFactory.Json)).StatusCode);

        var bank = await StatementRowAsync(factory, "EQ BANK GIC");
        Assert.False(bank.Hidden);
        Assert.Null(bank.GicId);
        Assert.Equal([("purchase", "2026-07-01", -12_000m, Flow.Transfer, false)], await RowsAsync(factory));

        // Back to 10,000 in the savings account: the chequing row stays; a GIC row moves to the new account on its own day.
        var savings = Gic(holding, 10_000m, 5m, "2026-07-01", "2027-07-01", GicInterest.CompoundAnnually, TestAccounts.Id(AccountType.Savings));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", savings, FinanceApiFactory.Json)).StatusCode);
        Assert.False((await StatementRowAsync(factory, "EQ BANK GIC")).Hidden);
        Assert.Equal(TestAccounts.Id(AccountType.Savings),
            await factory.QueryAsync(db => db.Transactions.Where(t => t.GicEvent == "purchase").Select(t => t.AccountId).SingleAsync()));
    }

    [Fact]
    public async Task ADescriptionThatAPersonWrote_Stays_AndAGeneratedOneFollowsTheIssuer()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var input = Gic(holding, 10_000m, 6m, "2026-07-01", "2027-07-01", GicInterest.PaidMonthly, Chequing);
        var gic = await AddAsync(client, input);
        var purchase = await factory.QueryAsync(db => db.Transactions.SingleAsync(t => t.GicEvent == "purchase"));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"/api/Transaction/{purchase.Id}",
            new { description = "Our first GIC", categoryId = purchase.CategoryId }, FinanceApiFactory.Json)).StatusCode);

        var renamed = Gic(holding, 10_000m, 6m, "2026-07-01", "2027-07-01", GicInterest.PaidMonthly, Chequing, issuer: "Oaken");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", renamed, FinanceApiFactory.Json)).StatusCode);

        var descriptions = await factory.QueryAsync(db => db.Transactions.Where(t => t.GicId == gic.Id)
            .OrderBy(t => t.Date).Select(t => t.Description).ToListAsync());
        Assert.Equal("Our first GIC", descriptions[0]);
        Assert.All(descriptions.Skip(1), d => Assert.Equal("GIC interest · Oaken", d));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeletedRenewal_BringsBackTheMaturityOfTheGicThatItRenewed(bool renewalHasCashAccount)
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var first = await AddAsync(client, Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, Chequing));
        var before = await RowsAsync(factory);
        // 10,500 comes back and the renewal takes 4,000: the rest goes to the cash account, also when the renewal has none.
        var renewal = await AddAsync(client, Gic(holding, 4_000m, 4m, "2026-01-01", "2027-01-01", GicInterest.CompoundAnnually,
            renewalHasCashAccount ? Chequing : null), $"{Gics}/{first.Id}/renew");
        Assert.Equal(
            [
                ("purchase", "2025-01-01", -10_000m, Flow.Transfer, false),
                ("renewal", "2026-01-01", 6_500m, Flow.Transfer, false),
            ],
            await RowsAsync(factory));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{renewal.Id}")).StatusCode);

        Assert.Equal(3, before.Count);
        Assert.Equal(before, await RowsAsync(factory));
    }

    [Fact]
    public async Task ARenewalWithoutACashAccount_TakesNoTopUpFromTheCashAccountOfTheRenewedGic()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var first = await AddAsync(client, Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, Chequing));

        await AddAsync(client, Gic(holding, 11_000m, 4m, "2026-01-01", "2027-01-01", GicInterest.CompoundAnnually, null),
            $"{Gics}/{first.Id}/renew");

        Assert.Equal("purchase", Assert.Single(await RowsAsync(factory)).Event);
    }

    [Fact]
    public async Task ARenewal_MovesOnlyTheDifference_ThroughTheCashAccount()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var first = await AddAsync(client, Gic(holding, 10_000m, 5m, "2025-01-01", "2026-01-01", GicInterest.CompoundAnnually, Chequing));

        // 10,500 comes back at maturity; the renewal takes 11,000: 500 more from the cash account.
        var renewal = await AddAsync(client, Gic(holding, 11_000m, 4m, "2026-01-01", "2027-01-01", GicInterest.CompoundAnnually, Chequing),
            $"{Gics}/{first.Id}/renew");

        Assert.Equal(
            [
                ("purchase", "2025-01-01", -10_000m, Flow.Transfer, false),
                ("renewal", "2026-01-01", -500m, Flow.Transfer, false),
            ],
            await RowsAsync(factory));

        // Without the first GIC, the renewal is a GIC bought with new money.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{first.Id}")).StatusCode);
        Assert.Equal([("purchase", "2026-01-01", -11_000m, Flow.Transfer, false)], await RowsAsync(factory));
        Assert.Equal(renewal.Id, await factory.QueryAsync(db => db.Transactions.Select(t => t.GicId).SingleAsync(id => id != null)));
    }

    [Fact]
    public async Task TheDailyRun_AddsThePaymentsWhoseDayHasCome()
    {
        var time = new MovableTimeProvider(DateTimeOffset.Parse("2026-10-15T16:00:00Z"));
        await using var factory = new FinanceApiFactory(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(time)));
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        await AddAsync(client, Gic(holding, 10_000m, 6m, "2026-10-01", "2027-10-01", GicInterest.PaidMonthly, Chequing));
        Assert.Single(await RowsAsync(factory));

        time.Now = DateTimeOffset.Parse("2026-11-02T16:00:00Z");
        using (var scope = factory.Services.CreateScope())
        {
            var changes = scope.ServiceProvider.GetRequiredService<FinanceChanges>();
            var cash = scope.ServiceProvider.GetRequiredService<GicCash>();
            var result = await changes.RunAsync(ChangeEffect.Spending, ct => cash.SyncAsync(cancellationToken: ct));
            Assert.Single(result.Added);
        }

        Assert.Contains(("interest-20261101", "2026-11-01", 50m, Flow.Income, false), await RowsAsync(factory));
    }

    [Theory]
    [InlineData("CreditCard", "The money of a GIC comes from a chequing or savings account.")]
    [InlineData("Holding", "Choose another account than the one that holds the GIC.")]
    [InlineData("Unknown", "This account does not exist.")]
    public async Task TheCashAccount_IsAnotherChequingOrSavingsAccount(string which, string message)
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var cash = which switch
        {
            "CreditCard" => TestAccounts.Id(AccountType.CreditCard),
            "Holding" => holding,
            _ => Guid.NewGuid(),
        };

        var response = await client.PostAsJsonAsync(Gics,
            Gic(holding, 10_000m, 5m, "2026-01-01", "2027-01-01", GicInterest.CompoundAnnually, cash), FinanceApiFactory.Json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        Assert.Equal(message, Assert.Single(problem.Errors["cashAccountId"]));
    }

    /// <summary>A clock that a test can move.</summary>
    private sealed class MovableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
