using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Contracts;
using Hestia.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>The cash out of a cashable GIC before its maturity, and the kinds of fixed-income products.</summary>
public class GicCashOutTests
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

    private static object Gic(Guid accountId, string start = "2026-01-01", string maturity = "2028-01-01", bool cashable = true,
        Guid? cashAccountId = null, GicKind? kind = null, decimal principal = 10_000m, string issuer = "EQ Bank") =>
        new
        {
            accountId, issuer, principal, rate = 6m, startDate = start, maturityDate = maturity, cashable, cashAccountId, kind,
        };

    private static async Task<GicOutputDto> AddAsync(HttpClient client, object gic, string url = Gics)
    {
        var response = await client.PostAsJsonAsync(url, gic, FinanceApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<GicOutputDto>();
    }

    private static Task<HttpResponseMessage> CashOutAsync(HttpClient client, Guid id, string? date = null) =>
        client.PostAsJsonAsync($"{Gics}/{id}/cash-out", new { date }, FinanceApiFactory.Json);

    private static async Task<string> RefusalAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        Assert.True(problem.Errors.ContainsKey(field), $"No error for {field}: {string.Join(", ", problem.Errors.Keys)}");
        return Assert.Single(problem.Errors[field]);
    }

    private static async Task<string?> ConflictAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return (await response.ReadAsync<ProblemDetails>()).Detail;
    }

    /// <summary>The rows about GICs: (event, date, signed amount, description), by date and event.</summary>
    private static Task<List<(string? Event, string Date, decimal Amount, string Description)>> RowsAsync(FinanceApiFactory factory) =>
        factory.QueryAsync(async db => (await db.Transactions.IgnoreQueryFilters().Where(t => t.GicId != null).ToListAsync())
            .Where(t => t.Hash.StartsWith(GicCash.HashPrefix))
            .OrderBy(t => t.Date).ThenBy(t => t.GicEvent)
            .Select(t => (t.GicEvent, t.Date.ToString("yyyy-MM-dd"),
                t.TransactionType == TransactionType.Credit ? t.Amount : -t.Amount, t.Description))
            .ToList());

    [Fact]
    public async Task ACashedGic_EndsOnThatDay_WithItsInterestUpToThen_AndTheUndoBringsTheTermBack()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var gic = await AddAsync(client, Gic(await HoldingAccountAsync(client), cashAccountId: Chequing));

        var response = await CashOutAsync(client, gic.Id, "2026-07-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cashed = await response.ReadAsync<GicOutputDto>();
        // 181 days at 6% on 10,000: 297.53, paid out on July 1st. The maturity date stays as it was bought.
        Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2028, 1, 1), GicStatus.Matured), (cashed.CashedOn, cashed.MaturityDate, cashed.Status));
        Assert.Equal((297.53m, 10_297.53m, 0), (cashed.TotalInterest, cashed.MaturityValue, cashed.DaysToMaturity));
        Assert.Equal(
            [
                ("purchase", "2026-01-01", -10_000m, "GIC purchase · EQ Bank"),
                ("maturity", "2026-07-01", 10_000m, "GIC cashed early · EQ Bank"),
                ("maturity-interest", "2026-07-01", 297.53m, "GIC interest · EQ Bank"),
            ],
            await RowsAsync(factory));
        // The list is by the day each GIC ends: the cashed GIC comes before one that matures in 2027.
        var later = await AddAsync(client, Gic(gic.AccountId, maturity: "2027-01-01", issuer: "Oaken"));
        var all = await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>();
        Assert.Equal([(gic.Id, (DateOnly?)new DateOnly(2026, 7, 1)), (later.Id, null)], all.Select(g => (g.Id, g.CashedOn)));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{later.Id}")).StatusCode);

        // The undo: the GIC runs to 2028 again, and the money of July is not back yet.
        var undone = await (await client.DeleteAsync($"{Gics}/{gic.Id}/cash-out")).ReadAsync<GicOutputDto>();
        Assert.Equal((null, GicStatus.Active), (undone.CashedOn, undone.Status));
        Assert.Equal(["purchase"], (await RowsAsync(factory)).Select(r => r.Event));
        // An undo of a GIC that is not cashed changes nothing.
        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"{Gics}/{gic.Id}/cash-out")).StatusCode);
    }

    [Fact]
    public async Task TheCashOut_IsTodayByDefault_InsideTheTerm_AndOnlyOnce()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var gic = await AddAsync(client, Gic(holding));

        const string term = "A GIC is cashed after its start (2026-01-01) and before its maturity (2028-01-01).";
        Assert.Equal(term, await RefusalAsync(await CashOutAsync(client, gic.Id, "2026-01-01"), "date"));
        Assert.Equal(term, await RefusalAsync(await CashOutAsync(client, gic.Id, "2025-12-01"), "date"));
        Assert.Equal("The day of the cash out must not be after today.",
            await RefusalAsync(await CashOutAsync(client, gic.Id, "2026-10-16"), "date"));
        Assert.Equal(HttpStatusCode.NotFound, (await CashOutAsync(client, Guid.NewGuid())).StatusCode);

        // Without a body: today.
        var today = await (await client.PostAsync($"{Gics}/{gic.Id}/cash-out", null)).ReadAsync<GicOutputDto>();
        Assert.Equal(new DateOnly(2026, 10, 15), today.CashedOn);
        Assert.Equal("This GIC was cashed on 2026-10-15 already.", await ConflictAsync(await CashOutAsync(client, gic.Id, "2026-09-01")));

        // A GIC that is not cashable pays out at maturity only.
        var locked = await AddAsync(client, Gic(holding, cashable: false));
        Assert.Equal("This GIC is not cashable: it pays out at maturity only.", await ConflictAsync(await CashOutAsync(client, locked.Id)));
    }

    [Fact]
    public async Task ACashedGic_StaysCashable_AndItsCashDayStaysInsideTheTerm()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var gic = await AddAsync(client, Gic(holding));
        Assert.Equal(HttpStatusCode.OK, (await CashOutAsync(client, gic.Id, "2026-07-01")).StatusCode);

        Assert.Equal("This GIC was cashed on 2026-07-01. Undo the cash out first.",
            await RefusalAsync(await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, cashable: false), FinanceApiFactory.Json), "cashable"));
        Assert.StartsWith("This GIC was cashed on 2026-07-01: that day must be after the start and before the maturity.",
            await RefusalAsync(await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, maturity: "2026-07-01"), FinanceApiFactory.Json), "maturityDate"));
        Assert.StartsWith("This GIC was cashed on 2026-07-01",
            await RefusalAsync(await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, start: "2026-07-01"), FinanceApiFactory.Json), "maturityDate"));

        // Other changes keep the cash out.
        var changed = await (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, issuer: "Oaken"), FinanceApiFactory.Json))
            .ReadAsync<GicOutputDto>();
        Assert.Equal(("Oaken", new DateOnly(2026, 7, 1)), (changed.Issuer, changed.CashedOn));
    }

    [Fact]
    public async Task ACashedGic_IsRenewedFromItsCashDay_AndAGicWithARenewalIsNotCashedOut()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);
        var gic = await AddAsync(client, Gic(holding));
        Assert.Equal(HttpStatusCode.OK, (await CashOutAsync(client, gic.Id, "2026-07-01")).StatusCode);

        var renewUrl = $"{Gics}/{gic.Id}/renew";
        Assert.Equal("A renewal starts when the GIC was cashed (2026-07-01) or later.",
            await RefusalAsync(await client.PostAsJsonAsync(renewUrl, Gic(holding, start: "2026-06-30", maturity: "2027-07-01"),
                FinanceApiFactory.Json), "startDate"));
        var renewal = await AddAsync(client, Gic(holding, start: "2026-07-01", maturity: "2027-07-01", principal: 10_297.53m), renewUrl);
        Assert.Equal(gic.Id, renewal.RenewedFromId);
        // The cashed GIC can still be changed: its maturity date of 2028 is after the renewal start, its cash day is not.
        var edited = await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, issuer: "EQ Bank (cashed)"), FinanceApiFactory.Json);
        Assert.True(edited.IsSuccessStatusCode, await edited.Content.ReadAsStringAsync());

        // The renewal holds the money from July 1st: the original maturity date cannot come back.
        Assert.Equal("The renewal of this GIC starts on 2026-07-01, before its maturity. Change or delete the renewal first.",
            await ConflictAsync(await client.DeleteAsync($"{Gics}/{gic.Id}/cash-out")));

        // A GIC with a renewal is renewed at maturity: no cash out.
        Assert.Equal("This GIC has a renewal. Delete the renewal first to cash out the GIC.",
            await ConflictAsync(await CashOutAsync(client, (await AddRenewedAsync(client, holding)).Id, "2026-09-01")));
    }

    /// <summary>A cashable GIC of 2025 that was renewed on its maturity, on January 1st, 2026: the original.</summary>
    private static async Task<GicOutputDto> AddRenewedAsync(HttpClient client, Guid holding)
    {
        var original = await AddAsync(client, Gic(holding, start: "2025-01-01", maturity: "2027-01-01"));
        await AddAsync(client, Gic(holding, start: "2027-01-01", maturity: "2028-01-01"), $"{Gics}/{original.Id}/renew");
        return original;
    }

    [Fact]
    public async Task AKind_IsAGicByDefault_AndABond_IsNotInTheInsuranceReport()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var holding = await HoldingAccountAsync(client);

        var gic = await AddAsync(client, Gic(holding, issuer: "EQ Bank"));
        var deposit = await AddAsync(client, Gic(holding, issuer: "EQ Bank", kind: GicKind.TermDeposit));
        var bond = await AddAsync(client, Gic(holding, issuer: "Canada", kind: GicKind.Bond));
        Assert.Equal([GicKind.Gic, GicKind.TermDeposit, GicKind.Bond], [gic.Kind, deposit.Kind, bond.Kind]);
        var changed = await (await client.PutAsJsonAsync($"{Gics}/{gic.Id}", Gic(holding, kind: GicKind.Bond), FinanceApiFactory.Json))
            .ReadAsync<GicOutputDto>();
        Assert.Equal(GicKind.Bond, changed.Kind);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsync(Gics, new StringContent(
                $$"""{"accountId":"{{holding}}","issuer":"X","principal":1,"rate":1,"startDate":"2026-01-01","maturityDate":"2027-01-01","kind":"Stock"}""",
                System.Text.Encoding.UTF8, "application/json"))).StatusCode);

        // The GIC and the term deposit are insured deposits; the bonds are not.
        var report = await (await client.GetAsync("/api/Reports/gic-insurance")).ReadAsync<GicInsuranceReport>();
        var group = Assert.Single(report.Groups);
        Assert.Equal(("EQ Bank", 1), (group.Issuer, group.Count));
        Assert.Equal([deposit.Id], group.GicIds);
    }
}
