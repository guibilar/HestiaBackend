using System.Net;
using System.Text.Json;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Today.Contracts;
using Hestia.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Today.Tests;

/// <summary>
/// GET /api/today through the real host, with the finance reports from <see cref="FakeFinance"/>. The tiles come from the
/// Today module (as the signed-in user); the "Needs attention" items come from the Alerts module (T15), which reads its
/// reports as the system identity.
/// </summary>
public sealed class TodayEndpointTests
{
    private const string Today = "/api/today";

    /// <summary>A clock that stops at one moment.</summary>
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>A Today provider of another module, for the tests of order and failures.</summary>
    private sealed class OtherProvider(string module, int order, Func<CancellationToken, Task<TodayModuleCards>> cards) : ITodayCardProvider
    {
        public string Module => module;
        public int Order => order;
        public Task<TodayModuleCards> GetCardsAsync(TodayContext context, CancellationToken cancellationToken) => cards(cancellationToken);
    }

    private static TodayCard Card(string module, TodayCardType type, string kind) =>
        new($"{module.ToLowerInvariant()}.{kind}", module, type, kind, kind, null, null,
            new Dictionary<string, TodayValue>(), TodaySeverity.Neutral, null, null);

    private static HestiaApiFactory Host(FakeFinance finance, DateTimeOffset? now = null,
        Dictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null)
    {
        var all = new Dictionary<string, string?> { ["Hestia:TimeZone"] = FinanceData.TimeZone };
        foreach (var (key, value) in settings ?? [])
        {
            all[key] = value;
        }
        return new HestiaApiFactory(finance.HostSettings(all), configure =>
        {
            // These tests look at the Money cards and at the providers that a test adds. The providers and alert sources of
            // other modules (Documents) have their own tests.
            foreach (var provider in configure.Where(service => service.ServiceType == typeof(ITodayCardProvider) &&
                         service.ImplementationType?.Namespace?.StartsWith("Hestia.Modules.Today.", StringComparison.Ordinal) == false).ToList())
            {
                configure.Remove(provider);
            }
            foreach (var source in configure.Where(service => service.ServiceType == typeof(IAlertSource) &&
                         service.ImplementationType?.Namespace?.StartsWith("Hestia.Modules.Alerts.", StringComparison.Ordinal) == false).ToList())
            {
                configure.Remove(source);
            }
            if (now is { } moment)
            {
                configure.RemoveAll<TimeProvider>();
                configure.AddSingleton<TimeProvider>(new FixedTime(moment));
            }
            services?.Invoke(configure);
        });
    }

    private static async Task<TodayDto> GetTodayAsync(HttpClient client, string path = Today)
    {
        var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<TodayDto>();
    }

    private static TodayCard Single(TodayDto today, string id) => Assert.Single(today.Cards, card => card.Id == id);

    [Fact]
    public async Task WithoutSignIn_Is401()
    {
        await using var finance = new FakeFinance();
        await using var factory = new HestiaApiFactory(finance.HostSettings(), signedIn: false);

        var response = await factory.CreateClient().GetAsync(Today);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(finance.Calls);
    }

    [Fact]
    public async Task FinanceCards_MatchTheWebDashboard_ForTheSameData()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(FinanceData.Today, today.Date);
        Assert.Equal(new TodayModuleDto("Money", TodayModuleStatus.Complete), Assert.Single(today.Modules));
        Assert.Equal(
            new[]
            {
                "money.spent-this-month", "money.left-over-this-month", "money.net-worth", "money.budgets",
                $"money.budget-over.{FinanceData.GroceriesId}", "money.statements-not-imported",
                $"money.statements-behind.{FinanceData.TfsaId}", "money.price-changed.NETFLIX", "money.unsorted"
            },
            today.Cards.Select(card => card.Id));

        // Spent this month: 400 against a usual month by now (3000 × 5 / 30 = 500).
        var spent = Single(today, "money.spent-this-month");
        Assert.Equal((TodayCardType.Tile, "Spent this month", (decimal?)400m), (spent.Type, spent.Title, spent.Value!.Number));
        Assert.Equal("{difference} under a usual month by now", spent.Text);
        Assert.Equal(TodayValue.Money(100m), spent.Values["difference"]);
        Assert.Equal((TodaySeverity.Good, TodayTrend.Down), (spent.Severity, spent.Trend));

        var leftOver = Single(today, "money.left-over-this-month");
        Assert.Equal(TodayValue.Money(1600m), leftOver.Value);
        Assert.Equal(("Income less spending so far", TodaySeverity.Good), (leftOver.Text, leftOver.Severity));

        var netWorth = Single(today, "money.net-worth");
        Assert.Equal(TodayValue.Money(10500m), netWorth.Value);
        Assert.Equal("+{change} since last month", netWorth.Text);
        Assert.Equal(TodayValue.Money(500m), netWorth.Values["change"]);
        Assert.Equal((TodaySeverity.Good, TodayTrend.Up, "/money/net-worth"), (netWorth.Severity, netWorth.Trend, netWorth.Link));

        var budgets = Single(today, "money.budgets");
        Assert.Equal(TodayValue.Plain("1 of 2 over"), budgets.Value);
        Assert.Equal(("Review your budgets", TodaySeverity.Bad, "/money/budgets"), (budgets.Text, budgets.Severity, budgets.Link));

        // Needs attention: the same items, in the same order, as attention.spec.ts (plus the import reminder).
        var budget = Single(today, $"money.budget-over.{FinanceData.GroceriesId}");
        Assert.Equal((TodayCardType.Attention, "{budget} is over its limit ({used} used)", TodaySeverity.Bad),
            (budget.Type, budget.Text, budget.Severity));
        Assert.Equal(TodayValue.Plain("Groceries"), budget.Values["budget"]);
        Assert.Equal(TodayValue.Percent(120m), budget.Values["used"]);

        var notImported = Single(today, "money.statements-not-imported");
        Assert.Equal(TodayValue.Count(9), notImported.Values["days"]);
        Assert.Equal("/money/transactions#import", notImported.Link);

        var behind = Single(today, $"money.statements-behind.{FinanceData.TfsaId}");
        Assert.Equal("{account}: statements reach {reach}. Import last month's", behind.Text);
        Assert.Equal(TodayValue.Day(new DateOnly(2026, 6, 30)), behind.Values["reach"]);
        Assert.Equal($"/money/transactions?importAccount={FinanceData.TfsaId}#import", behind.Link);

        var price = Single(today, "money.price-changed.NETFLIX");
        Assert.Equal("{payment} went up from {from} to {to}", price.Text);
        Assert.Equal((TodayValue.Money(16.49m), TodayValue.Money(18.99m)), (price.Values["from"], price.Values["to"]));
        Assert.Equal("/money/subscriptions", price.Link);

        var unsorted = Single(today, "money.unsorted");
        Assert.Equal("{count} transaction is in Other because no rule names its merchant", unsorted.Text);
        Assert.Equal("/money/rules#unsorted", unsorted.Link);
    }

    [Fact]
    public async Task TheTiles_AndTheAlerts_ReadTheirReports_AndTheBudgetQueryAsksForAllActiveBudgets()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance);

        await GetTodayAsync(factory.CreateClient());

        // The tiles read their reports. T15: the attention items come from the Alerts module, which reads its own.
        // The agenda reads the GIC events through the Calendar.
        Assert.Equal(FinanceData.TileQueries.Concat(FinanceData.AlertQueries).Concat(FinanceData.AgendaQueries).Order(),
            finance.Calls.Select(call => call.Query).Order());
        Assert.All(finance.Arguments<BudgetFilterDto>(FinanceQuery.FilterBudgets), filter =>
            Assert.Equal((Status.Active, 1, 1000), (filter.Status, filter.Page, filter.PageSize)));
    }

    [Fact]
    public async Task AReadOnlyUser_CanCallIt()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestSignIn.ReadOnlyHeader, "yes");

        var today = await GetTodayAsync(client);

        Assert.Equal(TodayModuleStatus.Complete, Assert.Single(today.Modules).Status);
        Assert.NotEmpty(finance.Calls);
        Assert.Contains(today.Cards, card => card.Type == TodayCardType.Attention);
    }

    [Fact]
    public async Task TheGicsTile_ShowsTheValueOfTheGicsHeldToday_AfterTheFourTiles()
    {
        await using var finance = FinanceData.Fake();
        var held = new GicOutputDto { Issuer = "EQ Bank", AccountName = "TFSA", Status = GicStatus.Active, Value = 10_393.15m, MaturityDate = new DateOnly(2027, 7, 1) };
        var later = new GicOutputDto { Issuer = "Oaken", AccountName = "TFSA", Status = GicStatus.Upcoming, Value = 4_000m, MaturityDate = new DateOnly(2028, 1, 1) };
        // The rungs are by maturity date. One that is not bought yet matures first here.
        var soon = new GicOutputDto { Issuer = "Short", AccountName = "TFSA", Status = GicStatus.Upcoming, Value = 500m, MaturityDate = new DateOnly(2027, 1, 1) };
        finance.GicLadder = new GicLadderReport { Count = 3, TotalValue = 14_893.15m, NextMaturity = soon, Rungs = [soon, held, later] };
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal("money.gics", today.Cards[4].Id);
        var gics = Single(today, "money.gics");
        // Not the 4,000 of the one that is not bought yet: the net worth does not count it either.
        Assert.Equal((TodayValue.Money(10_393.15m), "Next: {issuer} on {date}", "/money/investments"), (gics.Value, gics.Text, gics.Link));
        Assert.Equal((TodayValue.Plain("EQ Bank"), TodayValue.Day(new DateOnly(2027, 7, 1))), (gics.Values["issuer"], gics.Values["date"]));
    }

    [Fact]
    public async Task WithOnlyGicsThatAreNotBoughtYet_ThereIsNoGicsTile()
    {
        await using var finance = FinanceData.Fake();
        var later = new GicOutputDto { Issuer = "Oaken", AccountName = "TFSA", Status = GicStatus.Upcoming, Value = 4_000m, MaturityDate = new DateOnly(2028, 1, 1) };
        finance.GicLadder = new GicLadderReport { Count = 1, TotalValue = 4_000m, NextMaturity = later, Rungs = [later] };
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(TodayModuleStatus.Complete, Assert.Single(today.Modules).Status);
        Assert.DoesNotContain(today.Cards, card => card.Kind == "gics");
    }

    [Fact]
    public async Task WhenTheGicLadderFails_ThereIsNoGicsTile_AndTheModuleIsPartial()
    {
        await using var finance = FinanceData.Fake();
        finance.Failing[FinanceQuery.GetGicLadder] = true;
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(TodayModuleStatus.Partial, Assert.Single(today.Modules).Status);
        Assert.DoesNotContain(today.Cards, card => card.Kind == "gics");
        Assert.Equal(TodayValue.Money(400m), Single(today, "money.spent-this-month").Value);
    }

    [Fact]
    public async Task OneReportFails_ItsTileHasNoValue_AndTheOtherCardsStay()
    {
        await using var finance = FinanceData.Fake();
        finance.Failing[FinanceQuery.GetNetWorth] = true;
        finance.Failing[FinanceQuery.GetRecurring] = true;
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(TodayModuleStatus.Partial, Assert.Single(today.Modules).Status);
        var netWorth = Single(today, "money.net-worth");
        Assert.Null(netWorth.Value);
        Assert.Equal("Could not load this", netWorth.Text);
        Assert.Equal(TodayValue.Money(400m), Single(today, "money.spent-this-month").Value);
        // The price change came from the recurring report: no item. The others stay.
        Assert.DoesNotContain(today.Cards, card => card.Kind == "price-changed");
        Assert.Contains(today.Cards, card => card.Kind == "unsorted");
    }

    [Fact]
    public async Task FinanceDown_TheMoneyModuleFails_AndTheAnswerIsStill200()
    {
        await using var finance = FinanceData.Fake();
        finance.FailAll = true;
        await using var factory = Host(finance, FinanceData.Now);

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(new TodayModuleDto("Money", TodayModuleStatus.Failed), Assert.Single(today.Modules));
        Assert.Empty(today.Cards);
    }

    [Fact]
    public async Task AProviderThatFails_OrDoesNotAnswer_GivesNoCards_AndTheOthersStay()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance, FinanceData.Now,
            new() { ["Today:ProviderTimeout"] = "00:00:02" },
            services =>
            {
                services.AddScoped<ITodayCardProvider>(_ => new OtherProvider("Broken", 100,
                    _ => throw new InvalidOperationException("Broken on purpose.")));
                services.AddScoped<ITodayCardProvider>(_ => new OtherProvider("Slow", 200, async cancellationToken =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
                    return new TodayModuleCards([]);
                }));
            });

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(
            new[] { ("Money", TodayModuleStatus.Complete), ("Broken", TodayModuleStatus.Failed), ("Slow", TodayModuleStatus.Failed) },
            today.Modules.Select(m => (m.Module, m.Status)));
        Assert.All(today.Cards, card => Assert.Equal("Money", card.Module));
        Assert.Equal(9, today.Cards.Count);
    }

    [Fact]
    public async Task Cards_AreInModuleOrder_TilesFirst_FinanceFirst()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance, FinanceData.Now, services: services =>
            services.AddScoped<ITodayCardProvider>(_ => new OtherProvider("Documents", 100, _ => Task.FromResult(
                new TodayModuleCards(
                [
                    Card("Documents", TodayCardType.Attention, "expiring"),
                    Card("Documents", TodayCardType.Tile, "count"),
                    // Another module's card: left out.
                    Card("Money", TodayCardType.Tile, "fake")
                ])))));

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(new[] { "Money", "Documents" }, today.Modules.Select(m => m.Module));
        Assert.Equal(TodayModuleStatus.Complete, today.Modules[1].Status);
        var order = today.Cards.Select(card => $"{card.Module}:{card.Type}").Distinct().ToList();
        Assert.Equal(new[] { "Money:Tile", "Documents:Tile", "Money:Attention", "Documents:Attention" }, order);
        Assert.DoesNotContain(today.Cards, card => card.Id == "money.fake");
    }

    [Fact]
    public async Task TheAnswer_IsKeptForEachUser_AndRefreshMakesANewOne()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance, FinanceData.Now);
        var client = factory.CreateClient();
        var readOnly = factory.CreateClient();
        readOnly.DefaultRequestHeaders.Add(TestSignIn.ReadOnlyHeader, "yes");
        // With each answer: the tiles, and the agenda (the GIC events).
        var tiles = FinanceData.TileQueries.Length + FinanceData.AgendaQueries.Length;
        var alerts = FinanceData.AlertQueries.Length;

        // The first answer: the tiles, and the first alert check since the start.
        var first = await GetTodayAsync(client);
        var second = await GetTodayAsync(client);
        Assert.Equal(tiles + alerts, finance.Calls.Count);
        Assert.Equal(first.GeneratedAt, second.GeneratedAt);

        // The read-only scope has its own answer. The alerts are stored: no new check.
        await GetTodayAsync(readOnly);
        Assert.Equal((2 * tiles) + alerts, finance.Calls.Count);

        // Pull to refresh: new tiles, and a new alert check.
        var refreshed = await GetTodayAsync(client, $"{Today}?refresh=true");
        Assert.Equal((3 * tiles) + (2 * alerts), finance.Calls.Count);
        Assert.Equal(first.Cards.Select(card => card.Id), refreshed.Cards.Select(card => card.Id));
    }

    [Fact]
    public async Task ADismissedAlert_IsNotInTheNextAnswer_AndUndoBringsItBack()
    {
        await using var finance = FinanceData.Fake();
        await using var factory = Host(finance, FinanceData.Now);
        var client = factory.CreateClient();
        var card = (await GetTodayAsync(client)).Cards.First(c => c.Type == TodayCardType.Attention);
        var dismissal = $"/api/alerts/{card.AlertId}/dismiss";

        // No refresh, and within the time that an answer is kept.
        (await client.PostAsync(dismissal, null)).EnsureSuccessStatusCode();
        Assert.DoesNotContain((await GetTodayAsync(client)).Cards, c => c.Id == card.Id);

        (await client.DeleteAsync(dismissal)).EnsureSuccessStatusCode();
        Assert.Contains((await GetTodayAsync(client)).Cards, c => c.AlertId == card.AlertId);
    }

    [Fact]
    public async Task APartialAnswer_IsNotKept_AndThePartialAlertsAreCheckedAgain()
    {
        await using var finance = FinanceData.Fake();
        // Only the alert rules read the accounts.
        finance.Failing[FinanceQuery.GetAccounts] = true;
        await using var factory = Host(finance, FinanceData.Now);
        var client = factory.CreateClient();

        var first = await GetTodayAsync(client);
        Assert.Equal(TodayModuleStatus.Partial, Assert.Single(first.Modules).Status);
        Assert.DoesNotContain(first.Cards, card => card.Kind is "statements-behind" or "statements-not-imported");

        finance.Failing.Clear();
        var second = await GetTodayAsync(client);

        Assert.Equal(TodayModuleStatus.Complete, Assert.Single(second.Modules).Status);
        Assert.Contains(second.Cards, card => card.Kind == "statements-behind");
        Assert.Equal(2 * (FinanceData.TileQueries.Length + FinanceData.AgendaQueries.Length + FinanceData.AlertQueries.Length), finance.Calls.Count);
    }

    /// <summary>Alerts that fail at first, then answer with none.</summary>
    private sealed class FlakyAlerts : IAlertQueries
    {
        public int Calls;

        public long DismissalVersion => 0;

        public Task<AlertList> GetOpenAsync(AlertListOptions options, CancellationToken cancellationToken = default) =>
            Interlocked.Increment(ref Calls) == 1
                ? throw new InvalidOperationException("Broken on purpose.")
                : Task.FromResult(new AlertList(null, [], []));
    }

    [Fact]
    public async Task AnAnswerWithoutTheAlerts_IsNotKept()
    {
        await using var finance = FinanceData.Fake();
        var alerts = new FlakyAlerts();
        await using var factory = Host(finance, FinanceData.Now, services: services =>
        {
            services.RemoveAll<IAlertQueries>();
            services.AddSingleton<IAlertQueries>(alerts);
        });
        var client = factory.CreateClient();

        await GetTodayAsync(client);
        await GetTodayAsync(client);

        Assert.Equal(2, alerts.Calls);
    }

    [Fact]
    public async Task TheDay_IsTheDayInTheTimeZoneOfTheHost()
    {
        await using var finance = FinanceData.Fake();
        // 03:00 UTC on October 1st is still September 30th in Toronto.
        await using var factory = Host(finance, new DateTimeOffset(2026, 10, 1, 3, 0, 0, TimeSpan.Zero));

        var today = await GetTodayAsync(factory.CreateClient());

        Assert.Equal(new DateOnly(2026, 9, 30), today.Date);
    }

    [Fact]
    public async Task TheOpenApiDocument_DescribesTheTodayEndpoint()
    {
        await using var finance = new FakeFinance();
        await using var factory = new HestiaApiFactory(finance.HostSettings());

        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var get = document.RootElement.GetProperty("paths").GetProperty("/api/today").GetProperty("get");
        Assert.Equal("GetToday", get.GetProperty("operationId").GetString());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("TodayDto", out _));
        Assert.True(schemas.TryGetProperty("TodayCard", out _));
        // The Finance endpoints are in the document too, as the endpoints of every module.
        var accounts = document.RootElement.GetProperty("paths").GetProperty("/api/Accounts").GetProperty("get");
        Assert.Equal("ListAccounts", accounts.GetProperty("operationId").GetString());
        Assert.True(schemas.TryGetProperty("TransactionOutputDto", out _));
    }
}
