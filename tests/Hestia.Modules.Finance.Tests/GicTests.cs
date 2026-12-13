using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Contracts;
using Hestia.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>GICs through the API: the stored terms, the amounts of the day, the ladder, and the ladder preview.</summary>
public class GicTests
{
    private const string Gics = "/api/Gics";

    /// <summary>Today is October 15th, 2026 in the reporting time zone.</summary>
    private static FinanceApiFactory FactoryOnOctober15() => new(services =>
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.Parse("2026-10-15T16:00:00Z")))));

    private static async Task<AccountOutputDto> AddAccountAsync(HttpClient client, string name, AccountType type = AccountType.Investment,
        RegisteredPlan plan = RegisteredPlan.None)
    {
        var response = await client.PostAsJsonAsync("/api/Accounts", new { name, type, format = StatementFormat.Manual, plan }, FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<AccountOutputDto>();
    }

    private static object Gic(Guid accountId, string issuer, decimal principal, decimal rate, string start, string maturity,
        GicInterest? interest = null, bool cashable = false, string? note = null) =>
        new { accountId, issuer, principal, rate, startDate = start, maturityDate = maturity, interest, cashable, note };

    private static async Task<GicOutputDto> AddAsync(HttpClient client, object gic)
    {
        var response = await client.PostAsJsonAsync(Gics, gic, FinanceApiFactory.Json);
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<GicOutputDto>();
    }

    private static async Task<string> RefusalAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        Assert.True(problem.Errors.ContainsKey(field), $"No error for {field}: {string.Join(", ", problem.Errors.Keys)}");
        return Assert.Single(problem.Errors[field]);
    }

    [Fact]
    public async Task AGic_IsStored_WithItsAmountsToday_AndThePlanOfItsAccount()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var tfsa = await AddAccountAsync(client, "EQ TFSA", plan: RegisteredPlan.Tfsa);

        var added = await AddAsync(client, Gic(tfsa.Id, "  EQ Bank ", 10_000m, 5m, "2026-01-01", "2029-01-01", note: " 3-year rung "));

        Assert.Equal(("EQ Bank", "EQ TFSA", RegisteredPlan.Tfsa, GicInterest.CompoundAnnually, "3-year rung"),
            (added.Issuer, added.AccountName, added.Plan, added.Interest, added.Note));
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2029, 1, 1), GicStatus.Active), (added.StartDate, added.MaturityDate, added.Status));
        // 287 days of the first year: 10,000 x 5% x 287 / 365 = 393.15.
        Assert.Equal((10_393.15m, 393.15m, 11_576.25m, 1_576.25m), (added.Value, added.InterestEarned, added.MaturityValue, added.TotalInterest));
        Assert.Equal((1096, 809), (added.TermDays, added.DaysToMaturity));

        var listed = Assert.Single(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>());
        Assert.Equal((added.Id, added.Value), (listed.Id, listed.Value));
    }

    [Fact]
    public async Task AGic_CanChange_AndBeDeleted_AndAnUnknownOneIs404()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Brokerage");
        var savings = await AddAccountAsync(client, "HISA", AccountType.Savings);
        var gic = await AddAsync(client, Gic(account.Id, "Tangerine", 5_000m, 4m, "2026-06-01", "2027-06-01"));

        var response = await client.PutAsJsonAsync($"{Gics}/{gic.Id}",
            Gic(savings.Id, "Oaken", 6_000m, 4.5m, "2026-06-01", "2028-06-01", GicInterest.PaidAnnually, cashable: true), FinanceApiFactory.Json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadAsync<GicOutputDto>();
        Assert.Equal((gic.Id, "Oaken", "HISA", 6_000m, 4.5m, GicInterest.PaidAnnually, true, (string?)null),
            (updated.Id, updated.Issuer, updated.AccountName, updated.Principal, updated.Rate, updated.Interest, updated.Cashable, updated.Note));
        // Two payments of 270; the second comes with the principal.
        Assert.Equal((6_270m, 540m), (updated.MaturityValue, updated.TotalInterest));

        var unknown = $"{Gics}/{Guid.NewGuid()}";
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(unknown, Gic(savings.Id, "X", 1m, 1m, "2026-01-01", "2027-01-01"), FinanceApiFactory.Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(unknown)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{gic.Id}")).StatusCode);
        Assert.Empty(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>());
    }

    [Fact]
    public async Task TermsThatCannotBe_AreRefused()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Brokerage");
        var chequing = await AddAccountAsync(client, "Bank", AccountType.Chequing);
        Task<HttpResponseMessage> Post(object gic) => client.PostAsJsonAsync(Gics, gic, FinanceApiFactory.Json);

        Assert.Contains("after the start", await RefusalAsync(await Post(Gic(account.Id, "EQ", 100m, 4m, "2026-01-01", "2026-01-01")), "MaturityDate"));
        Assert.Contains("10 years", await RefusalAsync(await Post(Gic(account.Id, "EQ", 100m, 4m, "2026-01-01", "2036-01-02")), "MaturityDate"));
        Assert.Contains("3 decimal places", await RefusalAsync(await Post(Gic(account.Id, "EQ", 100m, 4.1234m, "2026-01-01", "2027-01-01")), "Rate"));
        Assert.Contains("2 decimal places", await RefusalAsync(await Post(Gic(account.Id, "EQ", 100.001m, 4m, "2026-01-01", "2027-01-01")), "Principal"));
        await RefusalAsync(await Post(Gic(account.Id, "EQ", 0m, 4m, "2026-01-01", "2027-01-01")), "Principal");
        await RefusalAsync(await Post(Gic(account.Id, "EQ", 100m, 31m, "2026-01-01", "2027-01-01")), "Rate");
        await RefusalAsync(await Post(Gic(account.Id, "", 100m, 4m, "2026-01-01", "2027-01-01")), "Issuer");
        await RefusalAsync(await Post(new { issuer = "EQ", principal = 100m, rate = 4m, startDate = "2026-01-01", maturityDate = "2027-01-01" }), "AccountId");
        Assert.Contains("savings or investment", await RefusalAsync(await Post(Gic(chequing.Id, "EQ", 100m, 4m, "2026-01-01", "2027-01-01")), "accountId"));
        Assert.Contains("does not exist", await RefusalAsync(await Post(Gic(Guid.NewGuid(), "EQ", 100m, 4m, "2026-01-01", "2027-01-01")), "accountId"));
        Assert.Empty(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>());
    }

    [Fact]
    public async Task AnAccountThatHoldsAGic_CannotBeDeleted()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Brokerage");
        var gic = await AddAsync(client, Gic(account.Id, "EQ", 100m, 4m, "2026-01-01", "2027-01-01"));

        var refused = await client.DeleteAsync($"/api/Accounts/{account.Id}");

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("holds 1 GIC", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{gic.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/Accounts/{account.Id}")).StatusCode);
    }

    [Fact]
    public async Task TheLadder_HasTheGicsThatAreNotMatured_ByMaturity_WithEachYear()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Brokerage");
        var long5 = await AddAsync(client, Gic(account.Id, "Oaken", 3_000m, 5m, "2026-01-01", "2030-01-01"));
        var short1 = await AddAsync(client, Gic(account.Id, "EQ", 1_000m, 3m, "2026-01-01", "2027-01-01", GicInterest.Simple));
        var upcoming = await AddAsync(client, Gic(account.Id, "Tangerine", 2_000m, 4m, "2026-11-01", "2027-11-01", GicInterest.Simple));
        await AddAsync(client, Gic(account.Id, "Old", 9_000m, 2m, "2025-01-01", "2026-01-01"));   // matured: not a rung

        var ladder = await (await client.GetAsync("/api/Reports/gic-ladder")).ReadAsync<GicLadderReport>();

        Assert.Equal((new DateOnly(2026, 10, 15), 3, 6_000m), (ladder.AsOf, ladder.Count, ladder.TotalPrincipal));
        Assert.Equal([short1.Id, upcoming.Id, long5.Id], ladder.Rungs.Select(r => r.Id));
        Assert.Equal(short1.Id, ladder.NextMaturity!.Id);
        // (3,000 x 5 + 1,000 x 3 + 2,000 x 4) / 6,000 = 4.333.
        Assert.Equal(4.333m, ladder.AverageRate);
        // From today, also for the one that has not started (17 days to its start and 365 of term):
        // (3,000 x 1,174 + 1,000 x 78 + 2,000 x 382) / 6,000 = 727.33.
        Assert.Equal(727, ladder.AverageDaysToMaturity);
        // 1,030 + 2,080 + 3,000 x 1.05^4 (3,646.52).
        Assert.Equal((6_756.52m, 756.52m), (ladder.TotalMaturityValue, ladder.TotalInterest));
        Assert.Equal(ladder.Rungs.Sum(r => r.Value), ladder.TotalValue);
        Assert.Equal(GicStatus.Upcoming, ladder.Rungs[1].Status);
        // 2028 and 2029 have no maturity: the gap of the ladder shows.
        Assert.Equal([(2027, 2, 3_000m, 3_110m), (2028, 0, 0m, 0m), (2029, 0, 0m, 0m), (2030, 1, 3_000m, 3_646.52m)],
            ladder.Years.Select(y => (y.Year, y.Count, y.Principal, y.MaturityValue)));
    }

    [Fact]
    public async Task WithoutGics_TheLadderIsEmpty()
    {
        await using var factory = FactoryOnOctober15();

        var ladder = await (await factory.CreateClient().GetAsync("/api/Reports/gic-ladder")).ReadAsync<GicLadderReport>();

        Assert.Equal((0, 0m, (decimal?)null, (int?)null), (ladder.Count, ladder.TotalPrincipal, ladder.AverageRate, ladder.AverageDaysToMaturity));
        Assert.Null(ladder.NextMaturity);
        Assert.Empty(ladder.Rungs);
        Assert.Empty(ladder.Years);
    }

    [Fact]
    public async Task ThePreview_SplitsTheAmountEqually_AndStoresNothing_AlsoForAReadOnlyUser()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestSignIn.ReadOnlyHeader, "yes");

        var response = await client.PostAsJsonAsync($"{Gics}/ladder-preview", new
        {
            amount = 10_000m,
            rungs = new[] { new { years = 3, rate = 4.5m }, new { years = 1, rate = 4m }, new { years = 2, rate = 4.25m } }
        }, FinanceApiFactory.Json);

        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var preview = await response.ReadAsync<GicLadderPreview>();
        Assert.Equal((new DateOnly(2026, 10, 15), GicInterest.CompoundAnnually, 10_000m), (preview.StartDate, preview.Interest, preview.Amount));
        // By maturity; the last rung of the request (2 years) got the cent that was left.
        Assert.Equal([(1, 3_333.33m, new DateOnly(2027, 10, 15)), (2, 3_333.34m, new DateOnly(2028, 10, 15)), (3, 3_333.33m, new DateOnly(2029, 10, 15))],
            preview.Rungs.Select(r => (r.Years, r.Principal, r.MaturityDate)));
        // 3,333.33 x 1.04 = 3,466.66; 3,333.34 x 1.0425^2 = 3,622.69; 3,333.33 x 1.045^3 = 3,803.88.
        Assert.Equal([3_466.66m, 3_622.69m, 3_803.88m], preview.Rungs.Select(r => r.MaturityValue));
        Assert.Equal((10_893.23m, 893.23m, 4.25m), (preview.TotalMaturityValue, preview.TotalInterest, preview.AverageRate));
        Assert.Equal([2027, 2028, 2029], preview.Years.Select(y => y.Year));
        Assert.Empty(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>());

        // A read-only user cannot add a GIC.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Gics, Gic(Guid.NewGuid(), "EQ", 100m, 4m, "2026-01-01", "2027-01-01"), FinanceApiFactory.Json)).StatusCode);
    }

    [Fact]
    public async Task APreviewThatCannotBe_IsRefused()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        Task<HttpResponseMessage> Post(object ladder) => client.PostAsJsonAsync($"{Gics}/ladder-preview", ladder, FinanceApiFactory.Json);

        await RefusalAsync(await Post(new { amount = 1_000m, rungs = Array.Empty<object>() }), "Rungs");
        await RefusalAsync(await Post(new { rungs = new[] { new { years = 1, rate = 4m } } }), "Amount");
        Assert.Contains("too small", await RefusalAsync(await Post(new { amount = 0.01m, rungs = new[] { new { years = 1, rate = 4m }, new { years = 2, rate = 4m } } }), "amount"));
    }

    [Fact]
    public async Task ARungOutOfItsLimits_OrAMissingOne_IsRefused()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        Task<HttpResponseMessage> Post(object ladder) => client.PostAsJsonAsync($"{Gics}/ladder-preview", ladder, FinanceApiFactory.Json);

        await RefusalAsync(await Post(new { amount = 100m, rungs = new[] { new { years = 0, rate = 4m } } }), "Rungs[0].Years");
        await RefusalAsync(await Post(new { amount = 100m, rungs = new[] { new { years = 1, rate = 4m }, new { years = 11, rate = 4m } } }), "Rungs[1].Years");
        await RefusalAsync(await Post(new { amount = 100m, rungs = new[] { new { years = 2, rate = 30.001m } } }), "Rungs[0].Rate");
        await RefusalAsync(await Post(new { amount = 100m, rungs = new object[] { new { rate = 4m } } }), "Rungs[0].Years");
        await RefusalAsync(await Post(new { amount = 100m, rungs = new object?[] { null } }), "Rungs[0].Years");
    }

    [Theory]
    [InlineData("0001-01-01", "0002-01-01")]
    [InlineData("1899-12-31", "1900-12-31")]
    [InlineData("2201-01-01", "2202-01-01")]
    [InlineData("9995-01-01", "9996-01-01")]
    public async Task AStartDateOutOfTheCalendarOfAGic_IsRefused(string start, string maturity)
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Brokerage");

        Assert.Contains("1900 to 2200", await RefusalAsync(
            await client.PostAsJsonAsync(Gics, Gic(account.Id, "EQ Bank", 1_000m, 4m, start, maturity), FinanceApiFactory.Json), "StartDate"));
        Assert.Contains("1900 to 2200", await RefusalAsync(
            await client.PostAsJsonAsync($"{Gics}/ladder-preview", new { amount = 100m, startDate = start, rungs = new[] { new { years = 10, rate = 4m } } }, FinanceApiFactory.Json),
            "StartDate"));
    }

    [Fact]
    public async Task NetWorth_CountsEachGic_AtItsValueOfTheDay_AndNotTwiceInAnInvestmentBalance()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var savings = await AddAccountAsync(client, "HISA", AccountType.Savings);
        var broker = await AddAccountAsync(client, "Broker");
        var ladder = await AddAccountAsync(client, "Ladder");
        var done = await AddAccountAsync(client, "Done");
        await client.PostAsJsonAsync($"/api/Accounts/{savings.Id}/Balances", new { date = "2026-09-30", amount = 2000m });
        await client.PostAsJsonAsync($"/api/Accounts/{broker.Id}/Balances", new { date = "2026-09-30", amount = 20_000m });
        await AddAsync(client, Gic(savings.Id, "EQ Bank", 10_000m, 5m, "2026-01-01", "2029-01-01"));
        await AddAsync(client, Gic(broker.Id, "Tangerine", 5_000m, 4m, "2026-07-01", "2027-07-01", GicInterest.Simple));
        await AddAsync(client, Gic(ladder.Id, "Oaken", 1_000m, 3m, "2026-08-01", "2027-08-01", GicInterest.Simple));
        // Paid out already, and not bought yet: neither is held today.
        await AddAsync(client, Gic(done.Id, "Old", 3_000m, 3m, "2025-01-01", "2026-01-01"));
        await AddAsync(client, Gic(done.Id, "Later", 4_000m, 3m, "2026-12-01", "2027-12-01"));

        var report = await (await client.GetAsync("/api/Reports/net-worth")).ReadAsync<NetWorthReport>();

        var byName = report.Accounts.ToDictionary(a => a.Name);
        // A savings balance is cash: the GIC is added. 10,000 x 5% x 287 / 365 = 393.15.
        Assert.Equal((12_393.15m, 10_393.15m, false), (byName["HISA"].Balance, byName["HISA"].Gics, byName["HISA"].GicsInBalance));
        // An investment balance has the GIC in it. 5,000 x 4% x 106 / 365 = 58.08.
        Assert.Equal((20_000m, 5_058.08m, true), (byName["Broker"].Balance, byName["Broker"].Gics, byName["Broker"].GicsInBalance));
        // No balance: the GIC is all that is known. 1,000 x 3% x 75 / 365 = 6.16.
        Assert.Equal((1_006.16m, 1_006.16m, false, null), (byName["Ladder"].Balance, byName["Ladder"].Gics, byName["Ladder"].GicsInBalance, byName["Ladder"].BalanceDate));
        Assert.Equal((null, null, false), (byName["Done"].Balance, byName["Done"].Gics, byName["Done"].GicsInBalance));
        Assert.Equal((33_399.31m, 0m, 33_399.31m, 16_457.39m), (report.Assets, report.Liabilities, report.NetWorth, report.Gics));

        var months = report.Months.ToDictionary(m => m.Month, m => (m.Assets, m.AccountsCounted));
        // December 2025: the last day of the GIC of "Done". 3,000 x 3% x 364 / 365 = 89.75.
        Assert.Equal((3_089.75m, 1), months["Dec 2025"]);
        // January to July: "Done" is paid out. The accounts with a balance are not known before it, also with a GIC.
        Assert.DoesNotContain("Jan 2026", months.Keys);
        Assert.DoesNotContain("Jul 2026", months.Keys);
        // August: the account without a balance is worth its GIC. 30 days: 2.47.
        Assert.Equal((1_002.47m, 1), months["Aug 2026"]);
        // September: the balances are known. 2,000 + 10,372.60 (272 days) + 20,000 + 1,004.93 (60 days).
        Assert.Equal((33_377.53m, 3), months["Sep 2026"]);
        Assert.Equal((33_399.31m, 3), months["Oct 2026"]);
    }

    [Fact]
    public async Task NetWorth_WithManyGics_AddsUp()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var random = new Random(20261015);
        var accounts = new List<AccountOutputDto>();
        for (var i = 0; i < 8; i++)
        {
            var account = await AddAccountAsync(client, $"Account {i}", i % 2 == 0 ? AccountType.Savings : AccountType.Investment);
            accounts.Add(account);
            // Some accounts have no balance, some one in the past year.
            if (i % 3 != 0)
            {
                var date = new DateOnly(2026, 10, 15).AddDays(-random.Next(0, 300)).ToString("yyyy-MM-dd");
                await client.PostAsJsonAsync($"/api/Accounts/{account.Id}/Balances", new { date, amount = random.Next(0, 50_000) });
            }
        }
        var interests = Enum.GetValues<GicInterest>();
        for (var i = 0; i < 40; i++)
        {
            // Starts from three years ago to one year ahead; terms from a month to five years.
            var start = new DateOnly(2026, 10, 15).AddDays(random.Next(-1100, 365));
            var maturity = start.AddMonths(random.Next(1, 61));
            await AddAsync(client, Gic(accounts[random.Next(accounts.Count)].Id, $"Issuer {i}", random.Next(100, 20_000), random.Next(0, 80) / 10m,
                start.ToString("yyyy-MM-dd"), maturity.ToString("yyyy-MM-dd"), interests[random.Next(interests.Length)]));
        }

        var report = await (await client.GetAsync("/api/Reports/net-worth")).ReadAsync<NetWorthReport>();
        var gics = await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>();

        Assert.Equal(report.Accounts.Where(a => !a.IsLiability).Sum(a => a.Balance ?? 0), report.Assets);
        Assert.Equal(report.Assets - report.Liabilities, report.NetWorth);
        Assert.Equal(report.Accounts.Where(a => a.Balance is not null).Sum(a => a.Gics ?? 0), report.Gics);
        Assert.True(report.Gics <= report.Assets);
        Assert.Equal((report.Assets, report.NetWorth), (report.Months[^1].Assets, report.Months[^1].NetWorth));
        foreach (var account in report.Accounts)
        {
            // The GICs of an account are the active ones of the GIC list, at the same value.
            var held = gics.Where(g => g.AccountId == account.Id && g.Status == GicStatus.Active).ToList();
            Assert.Equal(held.Count == 0 ? null : held.Sum(g => g.Value), account.Gics);
            if (account.Gics is not { } value) continue;
            if (account.BalanceDate is null)
            {
                Assert.Equal((value, false), (account.Balance, account.GicsInBalance));
            }
            else
            {
                Assert.Equal(account.Type == AccountType.Investment, account.GicsInBalance);
                Assert.True(account.GicsInBalance || account.Balance >= value);
            }
        }
        // No month is worth less than nothing, and none counts more accounts than exist.
        Assert.All(report.Months, month => Assert.True(month.Assets >= 0 && month.AccountsCounted <= report.Accounts.Count));
    }

    [Fact]
    public async Task GicEvents_AreThePaymentsOfTheDays_ByDayThenIssuer()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "EQ TFSA");
        var monthly = await AddAsync(client, Gic(account.Id, "Oaken", 12_000m, 5m, "2026-08-15", "2027-02-15", GicInterest.PaidMonthly));
        var compound = await AddAsync(client, Gic(account.Id, "EQ Bank", 10_000m, 5m, "2023-11-15", "2026-11-15"));
        await AddAsync(client, Gic(account.Id, "Later", 1_000m, 5m, "2027-06-01", "2028-06-01"));

        var events = await (await client.GetAsync("/api/Reports/gic-events?from=2026-10-15&to=2026-12-15")).ReadAsync<List<GicEvent>>();

        Assert.Equal(
        [
            (monthly.Id, "Oaken", "EQ TFSA", new DateOnly(2026, 10, 15), GicEventKind.InterestPayment, 50m),
            // The same day: by issuer.
            (compound.Id, "EQ Bank", "EQ TFSA", new DateOnly(2026, 11, 15), GicEventKind.Maturity, 11_576.25m),
            (monthly.Id, "Oaken", "EQ TFSA", new DateOnly(2026, 11, 15), GicEventKind.InterestPayment, 50m),
            (monthly.Id, "Oaken", "EQ TFSA", new DateOnly(2026, 12, 15), GicEventKind.InterestPayment, 50m),
        ], events.Select(e => (e.GicId, e.Issuer, e.AccountName, e.Date, e.Kind, e.Amount)));

        // One day, and the last payment with the principal.
        var maturity = Assert.Single(await (await client.GetAsync("/api/Reports/gic-events?from=2027-02-15&to=2027-02-15")).ReadAsync<List<GicEvent>>());
        Assert.Equal((GicEventKind.Maturity, 12_050m), (maturity.Kind, maturity.Amount));

        Assert.Equal("The last day must not be before the first day.",
            await RefusalAsync(await client.GetAsync("/api/Reports/gic-events?from=2026-12-15&to=2026-10-15"), "to"));
        // Without days: one year from today (October 15th, 2026), the last day included.
        var year = await (await client.GetAsync("/api/Reports/gic-events")).ReadAsync<List<GicEvent>>();
        Assert.Equal((6, new DateOnly(2026, 10, 15), new DateOnly(2027, 2, 15)), (year.Count, year[0].Date, year[^1].Date));
        var fromJune = await (await client.GetAsync("/api/Reports/gic-events?from=2027-06-01")).ReadAsync<List<GicEvent>>();
        Assert.Equal(("Later", new DateOnly(2028, 6, 1)), (Assert.Single(fromJune).Issuer, fromJune[0].Date));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/Reports/gic-events?from=soon&to=2026-12-15")).StatusCode);
    }

    [Fact]
    public async Task ARenewal_IsANewGic_LinkedToTheGicThatItRenews()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "EQ TFSA");
        var old = await AddAsync(client, Gic(account.Id, "EQ Bank", 10_000m, 5m, "2025-11-01", "2026-11-01"));
        Assert.Equal((null, null), (old.RenewedFromId, old.RenewedToId));

        // Before the maturity date: the money is not free yet.
        var early = await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, "EQ Bank", 10_500m, 4m, "2026-10-31", "2027-11-01"), FinanceApiFactory.Json);
        Assert.Equal("A renewal starts when the GIC matures (2026-11-01) or later.", await RefusalAsync(early, "startDate"));

        var response = await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, " Oaken ", 10_500m, 4m, "2026-11-01", "2027-11-01"), FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var renewal = await response.ReadAsync<GicOutputDto>();
        Assert.Equal(("Oaken", 10_500m, old.Id, null, GicStatus.Upcoming), (renewal.Issuer, renewal.Principal, renewal.RenewedFromId, renewal.RenewedToId, renewal.Status));

        var listed = await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>();
        Assert.Equal([(old.Id, null, renewal.Id), (renewal.Id, old.Id, null)], listed.Select(g => (g.Id, g.RenewedFromId, g.RenewedToId)));
        var ladder = await (await client.GetAsync("/api/Reports/gic-ladder")).ReadAsync<GicLadderReport>();
        Assert.Equal([renewal.Id, null], ladder.Rungs.Select(g => g.RenewedToId));

        // One renewal for each GIC; the renewal itself can be renewed (a chain).
        var again = await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, "Oaken", 10_500m, 4m, "2026-11-01", "2027-11-01"), FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var next = await client.PostAsJsonAsync($"{Gics}/{renewal.Id}/renew", Gic(account.Id, "Oaken", 10_920m, 4m, "2027-11-05", "2028-11-05"), FinanceApiFactory.Json);
        Assert.Equal(renewal.Id, (await next.ReadAsync<GicOutputDto>()).RenewedFromId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"{Gics}/{Guid.NewGuid()}/renew", Gic(account.Id, "X", 1m, 1m, "2026-11-01", "2027-11-01"), FinanceApiFactory.Json)).StatusCode);
        // The body has the rules of a new GIC.
        var noRate = await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", new { accountId = account.Id, issuer = "X", principal = 1m, startDate = "2026-11-01", maturityDate = "2027-11-01" }, FinanceApiFactory.Json);
        Assert.Equal(HttpStatusCode.BadRequest, noRate.StatusCode);
    }

    [Fact]
    public async Task TheDatesOfAGicAndItsRenewal_StayInOrder_AndADeleteUnlinks()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "EQ TFSA");
        var old = await AddAsync(client, Gic(account.Id, "EQ Bank", 10_000m, 5m, "2025-11-01", "2026-11-01"));
        var renewal = await (await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, "EQ Bank", 10_500m, 4m, "2026-11-03", "2027-11-03"), FinanceApiFactory.Json))
            .ReadAsync<GicOutputDto>();

        // The old GIC cannot mature after the start of its renewal; up to that day it can.
        var late = await client.PutAsJsonAsync($"{Gics}/{old.Id}", Gic(account.Id, "EQ Bank", 10_000m, 5m, "2025-11-01", "2026-11-04"), FinanceApiFactory.Json);
        Assert.Equal("The renewal of this GIC starts on 2026-11-03. The maturity date must not be after that day.", await RefusalAsync(late, "maturityDate"));
        var moved = await client.PutAsJsonAsync($"{Gics}/{old.Id}", Gic(account.Id, "EQ Bank", 10_000m, 5m, "2025-11-01", "2026-11-03"), FinanceApiFactory.Json);
        Assert.Equal((HttpStatusCode.OK, renewal.Id), (moved.StatusCode, (await moved.ReadAsync<GicOutputDto>()).RenewedToId));
        // The renewal cannot start before the maturity of the old GIC.
        var before = await client.PutAsJsonAsync($"{Gics}/{renewal.Id}", Gic(account.Id, "EQ Bank", 10_500m, 4m, "2026-11-02", "2027-11-03"), FinanceApiFactory.Json);
        Assert.Equal("A renewal starts when the GIC matures (2026-11-03) or later.", await RefusalAsync(before, "startDate"));
        var edited = await client.PutAsJsonAsync($"{Gics}/{renewal.Id}", Gic(account.Id, "EQ Bank", 10_600m, 4m, "2026-11-03", "2027-11-03"), FinanceApiFactory.Json);
        Assert.Equal((10_600m, old.Id), ((await edited.ReadAsync<GicOutputDto>()) is var e ? (e.Principal, e.RenewedFromId) : default));

        // Without its renewal the GIC can be renewed again.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{renewal.Id}")).StatusCode);
        Assert.Null(Assert.Single(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>()).RenewedToId);
        var second = await (await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, "Oaken", 10_500m, 4m, "2026-11-03", "2027-11-03"), FinanceApiFactory.Json))
            .ReadAsync<GicOutputDto>();
        // The renewal stays when the old GIC is deleted, as a GIC of its own.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Gics}/{old.Id}")).StatusCode);
        var left = Assert.Single(await (await client.GetAsync(Gics)).ReadAsync<List<GicOutputDto>>());
        Assert.Equal((second.Id, null), (left.Id, left.RenewedFromId));
    }

    [Fact]
    public async Task NetWorth_DoesNotDrop_WhenAGicIsRenewedOnItsMaturityDate()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var account = await AddAccountAsync(client, "Ladder", AccountType.Savings);
        // Matured on October 1st with 10,500; the renewal holds that money from the same day.
        var old = await AddAsync(client, Gic(account.Id, "EQ Bank", 10_000m, 5m, "2025-10-01", "2026-10-01", GicInterest.Simple));
        await client.PostAsJsonAsync($"{Gics}/{old.Id}/renew", Gic(account.Id, "EQ Bank", 10_500m, 0m, "2026-10-01", "2027-10-01", GicInterest.Simple), FinanceApiFactory.Json);

        var report = await (await client.GetAsync("/api/Reports/net-worth")).ReadAsync<NetWorthReport>();

        Assert.Equal((10_500m, 10_500m), (report.NetWorth, report.Gics));
    }

    [Fact]
    public async Task TheTaxReport_ListsTheIncomeOfAYear_AndPutsRegisteredPlansApart()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var open = await AddAccountAsync(client, "Brokerage");
        var tfsa = await AddAccountAsync(client, "EQ TFSA", plan: RegisteredPlan.Tfsa);
        var compound = await AddAsync(client, Gic(open.Id, "EQ Bank", 10_000m, 5m, "2025-07-01", "2028-07-01"));
        await AddAsync(client, Gic(tfsa.Id, "Oaken", 5_000m, 4m, "2025-03-01", "2026-03-01", GicInterest.Simple));
        // Not bought until 2027: no income in 2026.
        await AddAsync(client, Gic(open.Id, "Later", 1_000m, 3m, "2027-02-01", "2028-02-01"));

        var report = await (await client.GetAsync("/api/Reports/gic-tax")).ReadAsync<GicTaxReport>();

        Assert.Equal((2026, 500m, 200m), (report.Year, report.TaxableInterest, report.ShelteredInterest));
        Assert.Equal([("EQ Bank", true, 500m, compound.Id), ("Oaken", false, 200m, report.Gics[1].GicId)],
            report.Gics.Select(g => (g.Issuer, g.Taxable, g.Amount, g.GicId)));
        Assert.Equal((RegisteredPlan.Tfsa, "EQ TFSA"), (report.Gics[1].Plan, report.Gics[1].AccountName));

        var later = await (await client.GetAsync("/api/Reports/gic-tax?year=2028")).ReadAsync<GicTaxReport>();
        Assert.Equal(["EQ Bank", "Later"], later.Gics.Select(g => g.Issuer));
        Assert.Equal(551.25m + 30m, later.TaxableInterest);
        Assert.Empty((await (await client.GetAsync("/api/Reports/gic-tax?year=2030")).ReadAsync<GicTaxReport>()).Gics);
        Assert.Equal("The year must be from 1900 to 2210.", await RefusalAsync(await client.GetAsync("/api/Reports/gic-tax?year=1899"), "year"));
    }

    [Fact]
    public async Task TheInsuranceReport_GroupsByIssuerAndPlan_AgainstTheCdicLimit()
    {
        await using var factory = FactoryOnOctober15();
        var client = factory.CreateClient();
        var open = await AddAccountAsync(client, "Brokerage");
        var other = await AddAccountAsync(client, "EQ HISA", AccountType.Savings);
        var tfsa = await AddAccountAsync(client, "EQ TFSA", plan: RegisteredPlan.Tfsa);
        // One issuer outside a plan in two accounts (names in another case and spacing): 60,000 + 45,000 at 0%.
        // The smaller GIC matures first; the spelling of the larger one names the group.
        var first = await AddAsync(client, Gic(open.Id, "EQ Bank", 60_000m, 0m, "2026-01-01", "2027-01-01"));
        var second = await AddAsync(client, Gic(other.Id, " eq  bank ", 45_000m, 0m, "2025-12-01", "2026-12-01"));
        // The same issuer in a TFSA is another category; a matured GIC is paid out and does not count.
        await AddAsync(client, Gic(tfsa.Id, "EQ Bank", 90_000m, 0m, "2026-01-01", "2027-01-01"));
        await AddAsync(client, Gic(open.Id, "EQ Bank", 50_000m, 0m, "2025-01-01", "2026-01-01"));

        var report = await (await client.GetAsync("/api/Reports/gic-insurance")).ReadAsync<GicInsuranceReport>();

        Assert.Equal(100_000m, report.Limit);
        Assert.Equal([("EQ Bank", RegisteredPlan.None, 2, 105_000m, 5_000m), ("EQ Bank", RegisteredPlan.Tfsa, 1, 90_000m, 0m)],
            report.Groups.Select(g => (g.Issuer, g.Plan, g.Count, g.MaturityValue, g.OverLimit)));
        Assert.Equal([first.Id, second.Id], report.Groups[0].GicIds.Order());
    }
}
