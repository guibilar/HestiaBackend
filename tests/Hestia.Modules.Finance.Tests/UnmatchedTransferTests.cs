using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Application.Transfers;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Finance.Tests;

/// <summary>Transfers whose other side is missing: the matcher, the report, and the checked mark.</summary>
public class UnmatchedTransferTests
{
    private static readonly Guid Chequing = TestAccounts.Id(AccountType.Chequing);
    private static readonly Guid Savings = TestAccounts.Id(AccountType.Savings);
    private static readonly Guid Card = TestAccounts.Id(AccountType.CreditCard);
    private static readonly DateTime Today = new(2026, 9, 30, 0, 0, 0, DateTimeKind.Utc);

    private static Transaction Row(Guid account, string day, decimal amount, TransactionType type, Flow flow = Flow.Transfer,
        string description = "TRANSFER") => new()
    {
        Id = Guid.NewGuid(),
        AccountId = account,
        Date = DateTime.SpecifyKind(DateTime.Parse(day), DateTimeKind.Utc),
        Amount = amount,
        TransactionType = type,
        Flow = flow,
        Description = description,
        // PostgreSQL keeps one row per account and hash.
        Hash = Guid.NewGuid().ToString("N"),
    };

    private static Transaction Out(Guid account, string day, decimal amount, Flow flow = Flow.Transfer) =>
        Row(account, day, amount, TransactionType.Debit, flow);

    private static Transaction In(Guid account, string day, decimal amount, Flow flow = Flow.Transfer) =>
        Row(account, day, amount, TransactionType.Credit, flow);

    [Fact]
    public void BothSides_OnTwoAccounts_AFewDaysApart_AreMatched()
    {
        var unmatched = TransferMatcher.FindUnmatched(
            [Out(Chequing, "2026-09-01", 500), In(Savings, "2026-09-03", 500), Out(Chequing, "2026-09-10", 80), In(Card, "2026-09-15", 80)],
            Today);

        Assert.Empty(unmatched);
    }

    [Fact]
    public void SidesMoreThanTheWindowApart_OrOnTheSameAccount_OrOfAnotherAmount_AreNotMatched()
    {
        var late = Out(Chequing, "2026-09-01", 500);
        var lateIn = In(Savings, "2026-09-07", 500);
        var sameAccountOut = Out(Savings, "2026-09-10", 40);
        var sameAccountIn = In(Savings, "2026-09-10", 40);
        var other = Out(Chequing, "2026-09-12", 100);
        var otherIn = In(Savings, "2026-09-12", 100.01m);

        var unmatched = TransferMatcher.FindUnmatched([late, lateIn, sameAccountOut, sameAccountIn, other, otherIn], Today);

        Assert.Equal(6, unmatched.Count);
        // Newest first.
        Assert.Equal(DateTime.Parse("2026-09-12"), unmatched[0].Transaction.Date);
        Assert.Equal(late.Id, unmatched[^1].Transaction.Id);
    }

    [Fact]
    public void EachSideFindsItsClosestPartner()
    {
        var first = Out(Chequing, "2026-09-01", 200);
        var second = Out(Chequing, "2026-09-05", 200);
        var arrived = In(Savings, "2026-09-06", 200);

        var unmatched = TransferMatcher.FindUnmatched([first, second, arrived], Today);

        Assert.Equal(first.Id, Assert.Single(unmatched).Transaction.Id);
    }

    [Fact]
    public void ARowThatFitsButIsNoTransfer_IsTheProbableOtherSide()
    {
        var payment = Out(Chequing, "2026-09-10", 320);
        var countedAsRefund = In(Card, "2026-09-11", 320, Flow.Refund);
        var ignored = In(Savings, "2026-09-10", 320, Flow.Ignored);

        var row = Assert.Single(TransferMatcher.FindUnmatched([payment, countedAsRefund, ignored], Today));

        Assert.Equal(payment.Id, row.Transaction.Id);
        Assert.Equal(countedAsRefund.Id, row.PossibleMatch?.Id);
    }

    [Fact]
    public void GicRowsAreLeftOut_AndARecentSideCanStillArrive()
    {
        var gicPurchase = Out(Savings, "2026-09-01", 5000);
        gicPurchase.GicId = Guid.NewGuid();
        var recent = Out(Chequing, "2026-09-27", 60);
        var old = Out(Chequing, "2026-09-20", 70);

        var unmatched = TransferMatcher.FindUnmatched([gicPurchase, recent, old], Today);

        Assert.Equal(2, unmatched.Count);
        Assert.True(unmatched.Single(u => u.Transaction.Id == recent.Id).Recent);
        Assert.False(unmatched.Single(u => u.Transaction.Id == old.Id).Recent);
    }

    [Fact]
    public async Task TheReport_ListsTheMissingSides_AndACheckedOneOnlyWhenAskedFor()
    {
        await using var factory = new FinanceApiFactory();
        var lonely = Out(Chequing, "2026-08-03", 750);
        var spending = Out(Chequing, "2026-08-04", 12, Flow.Spending);
        await factory.SeedAsync(db =>
        {
            db.Transactions.AddRange(lonely, spending, Out(Chequing, "2026-08-10", 300), In(Savings, "2026-08-11", 300));
        });
        var client = factory.CreateClient();

        var report = await (await client.GetAsync("/api/Reports/unmatched-transfers")).ReadAsync<UnmatchedTransfersReport>();
        Assert.Equal(TransferMatcher.WindowDays, report.WindowDays);
        Assert.Equal(lonely.Id, Assert.Single(report.Transfers).Transaction.Id);
        Assert.Equal(0, report.CheckedCount);

        var check = await client.PutAsJsonAsync($"/api/Transaction/{lonely.Id}/TransferChecked", new { @checked = true });
        Assert.Equal(HttpStatusCode.OK, check.StatusCode);
        Assert.True((await check.ReadAsync<TransactionOutputDto>()).TransferChecked);

        var after = await (await client.GetAsync("/api/Reports/unmatched-transfers")).ReadAsync<UnmatchedTransfersReport>();
        Assert.Empty(after.Transfers);
        Assert.Equal(1, after.CheckedCount);
        var all = await (await client.GetAsync("/api/Reports/unmatched-transfers?includeChecked=true")).ReadAsync<UnmatchedTransfersReport>();
        Assert.True(Assert.Single(all.Transfers).Transaction.TransferChecked);

        var uncheck = await client.PutAsJsonAsync($"/api/Transaction/{lonely.Id}/TransferChecked", new { @checked = false });
        Assert.Equal(HttpStatusCode.OK, uncheck.StatusCode);
        Assert.False(await factory.QueryAsync(db => db.Transactions.Where(t => t.Id == lonely.Id).Select(t => t.TransferChecked).SingleAsync()));
    }

    [Fact]
    public async Task OnlyATransferCanBeChecked()
    {
        await using var factory = new FinanceApiFactory();
        var spending = Out(Chequing, "2026-08-04", 12, Flow.Spending);
        await factory.SeedAsync(db => db.Transactions.Add(spending));
        var client = factory.CreateClient();

        var refused = await client.PutAsJsonAsync($"/api/Transaction/{spending.Id}/TransferChecked", new { @checked = true });
        var missing = await client.PutAsJsonAsync($"/api/Transaction/{Guid.NewGuid()}/TransferChecked", new { @checked = true });
        var empty = await client.PutAsJsonAsync($"/api/Transaction/{spending.Id}/TransferChecked", new { });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Only a transfer", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }
}
