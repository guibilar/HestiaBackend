using System.Net;
using System.Net.Http.Json;
using Hestia.Modules.Finance.Application.Goals;
using Hestia.Modules.Finance.Contracts;
using Hestia.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>Savings goals through the API. T1 to T9 are the acceptance tests of the requirements of the goal tool.</summary>
public class GoalTests
{
    private static readonly Dictionary<int, decimal> EqBank = new()
    {
        [0] = 3.00m, [3] = 2.75m, [6] = 3.05m, [9] = 3.40m, [12] = 3.75m, [24] = 4.00m, [36] = 3.85m, [48] = 3.90m, [60] = 4.05m
    };

    private static FinanceApiFactory FactoryOn(string day) => new(services =>
        services.Replace(ServiceDescriptor.Singleton<TimeProvider>(new FixedTimeProvider(DateTimeOffset.Parse($"{day}T17:00:00Z")))));

    private static Dictionary<string, object?> Goal(string purchase, decimal monthly = 5_000m, decimal target = 400_000m) => new()
    {
        ["name"] = "Home", ["targetAmount"] = target, ["purchaseDate"] = purchase, ["monthlyDeposit"] = monthly,
        ["firstDepositDate"] = "2027-01-01", ["issuer"] = "EQ Bank", ["bufferDays"] = 0
    };

    private static async Task<T> SendAsync<T>(HttpClient client, HttpMethod method, string path, object? body = null)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, path)
        {
            Content = body is null ? null : JsonContent.Create(body, options: FinanceApiFactory.Json)
        });
        Assert.True(response.IsSuccessStatusCode, $"{path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return await response.ReadAsync<T>();
    }

    private static async Task<string> RefusalAsync(HttpClient client, HttpMethod method, string path, object body, string field)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: FinanceApiFactory.Json) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadAsync<HttpValidationProblemDetails>();
        Assert.True(problem.Errors.ContainsKey(field), $"No error for {field}: {string.Join(", ", problem.Errors.Keys)}");
        return problem.Errors[field][0];
    }

    private static Task<List<SavingsRateOutputDto>> SaveRatesAsync(HttpClient client, string? day = null, Dictionary<int, decimal>? rates = null) =>
        SendAsync<List<SavingsRateOutputDto>>(client, HttpMethod.Put, "/api/SavingsRates", new
        {
            issuer = "EQ Bank", effectiveDate = day, rates = (rates ?? EqBank).Select(rate => new { termMonths = rate.Key, rate = rate.Value })
        });

    private static Task<SavingsProfileDto> SaveProfileAsync(HttpClient client, decimal? tax, decimal? fhsaDeposits = null) =>
        SendAsync<SavingsProfileDto>(client, HttpMethod.Put, "/api/SavingsProfile", new { marginalTaxRate = tax, fhsaDeposits });

    private static Task<AccountOutputDto> AddAccountAsync(HttpClient client, string name, RegisteredPlan plan, decimal? room = null) =>
        SendAsync<AccountOutputDto>(client, HttpMethod.Post, "/api/Accounts",
            new { name, type = AccountType.Savings, format = StatementFormat.Manual, plan, contributionRoom = room });

    private static async Task<GoalPlan> AddGoalAsync(HttpClient client, object goal)
    {
        var added = await SendAsync<GoalOutputDto>(client, HttpMethod.Post, "/api/Goals", goal);
        return await PlanAsync(client, added.Id);
    }

    private static Task<GoalPlan> PlanAsync(HttpClient client, Guid id) => SendAsync<GoalPlan>(client, HttpMethod.Get, $"/api/Goals/{id}/plan");

    private static object Gic(Guid accountId, decimal principal, string start, string maturity, decimal rate = 4.05m) =>
        new { accountId, issuer = "EQ Bank", principal, rate, startDate = start, maturityDate = maturity };

    [Theory]
    [InlineData(60_000, 4.05, 60, 73_174.82)]
    [InlineData(5_000, 3.05, 6, 5_076.25)]
    public void T1_T2_TheValueOfOneGic(decimal amount, decimal rate, int months, decimal expected) =>
        Assert.Equal(expected, GoalPlanner.MaturityValue(amount, rate, months));

    [Theory]
    [InlineData("2032-06-01", 65, 360_584)]
    [InlineData("2032-12-01", 71, 397_949)]
    public async Task T3_T4_TheLadder(string purchase, int deposits, decimal beforeTax)
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);

        var plan = await AddGoalAsync(client, Goal(purchase));

        Assert.Equal((deposits, deposits, deposits * 5_000m), (plan.Deposits, plan.Steps.Count, plan.TotalDeposited));
        Assert.InRange(plan.Goal.TotalBeforeTax!.Value, beforeTax - 1m, beforeTax + 1m);
        Assert.Equal(plan.Goal.TotalBeforeTax, plan.Steps.Sum(step => step.ValueAtPurchase));
        Assert.Equal(plan.Goal.TotalBeforeTax, plan.TotalDeposited + plan.TotalInterest);
        Assert.All(plan.Steps, step => Assert.True(step.MaturityDate is null || step.MaturityDate <= plan.Goal.PurchaseDate));
    }

    [Fact]
    public async Task T5_T8_TheTax_AndWhatIsMissingWithoutTheRate()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);

        var without = await AddGoalAsync(client, Goal("2032-12-01"));
        Assert.Null(without.Goal.TotalAfterTax);
        Assert.Null(without.Goal.Gap);
        Assert.NotNull(without.Goal.TotalBeforeTax);
        var missing = Assert.Single(without.Goal.Missing);
        Assert.Equal(("marginalTaxRate", false), (missing.Field, missing.StopsThePlan));

        await SaveProfileAsync(client, 30m);
        var with = await PlanAsync(client, without.Goal.Id);
        Assert.InRange(with.Goal.TotalAfterTax!.Value, 385_063m, 385_065m);
        Assert.Empty(with.Goal.Missing);
        Assert.Equal(400_000m - with.Goal.TotalAfterTax, with.Goal.Gap);
    }

    [Fact]
    public async Task T6_AGicThatMaturesAfterThePurchase_IsRefused()
    {
        await using var factory = FactoryOn("2027-07-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        var account = await AddAccountAsync(client, "EQ", RegisteredPlan.None);
        var goal = (await AddGoalAsync(client, Goal("2032-06-01"))).Goal;
        var late = Gic(account.Id, 5_000m, "2027-07-01", "2032-07-01");

        Assert.Contains("after the purchase date", await RefusalAsync(client, HttpMethod.Post, $"/api/Goals/{goal.Id}/gics", late, "maturityDate"));
        Assert.Empty(await SendAsync<List<GicOutputDto>>(client, HttpMethod.Get, "/api/Gics"));

        // The other ways to the same state are closed too.
        var free = await SendAsync<GicOutputDto>(client, HttpMethod.Post, "/api/Gics", late);
        await RefusalAsync(client, HttpMethod.Put, $"/api/Gics/{free.Id}/goal", new { goalId = goal.Id }, "maturityDate");
        var fits = await SendAsync<GicOutputDto>(client, HttpMethod.Post, $"/api/Goals/{goal.Id}/gics", Gic(account.Id, 5_000m, "2027-07-01", "2031-07-01"));
        await RefusalAsync(client, HttpMethod.Put, $"/api/Gics/{fits.Id}", late, "maturityDate");
        await RefusalAsync(client, HttpMethod.Post, $"/api/Gics/{fits.Id}/renew", Gic(account.Id, 5_000m, "2031-07-01", "2032-07-01"), "maturityDate");
        await RefusalAsync(client, HttpMethod.Put, $"/api/Goals/{goal.Id}", Goal("2031-06-01"), "purchaseDate");
    }

    [Fact]
    public async Task T7_TheFhsaIsFilledFirst_AndADepositIsSplit()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        await SaveProfileAsync(client, 30m, fhsaDeposits: 0m);
        await AddAccountAsync(client, "EQ FHSA", RegisteredPlan.Fhsa, 8_000m);
        var goal = Goal("2027-07-01");
        goal["firstHome"] = true;

        var plan = await AddGoalAsync(client, goal);

        Assert.Equal([(RegisteredPlan.Fhsa, 5_000m), (RegisteredPlan.Fhsa, 3_000m), (RegisteredPlan.None, 2_000m), (RegisteredPlan.None, 5_000m)],
            plan.Steps.Take(4).Select(step => (step.Plan, step.Amount)));
        Assert.Equal("EQ FHSA", plan.NextSteps.Single().AccountName);

        // The FHSA is for a first home only.
        goal["firstHome"] = false;
        var other = await SendAsync<GoalOutputDto>(client, HttpMethod.Put, $"/api/Goals/{plan.Goal.Id}", goal);
        Assert.DoesNotContain((await PlanAsync(client, other.Id)).Steps, step => step.Plan == RegisteredPlan.Fhsa);
    }

    [Theory]
    [InlineData("2027-01-01", false)]
    [InlineData("2026-12-31", true)]
    public async Task T9_RatesOfMoreThanSevenDays_GiveAWarning(string day, bool warning)
    {
        await using var factory = FactoryOn("2027-01-08");
        var client = factory.CreateClient();
        Assert.All(await SaveRatesAsync(client, day), rate => Assert.Equal(warning, rate.Stale));

        var plan = await AddGoalAsync(client, Goal("2032-06-01"));

        Assert.Equal(warning, plan.Warnings.Any(w => w.Code == "staleRates"));
    }

    [Fact]
    public async Task AMissingRateOrRoom_StopsThePlan_AndNothingIsGuessed()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await AddAccountAsync(client, "TFSA", RegisteredPlan.Tfsa);
        await AddAccountAsync(client, "FHSA", RegisteredPlan.Fhsa);
        await SaveRatesAsync(client, rates: EqBank.Where(rate => rate.Key != 9).ToDictionary());
        var goal = Goal("2028-01-01");
        goal["firstHome"] = true;

        var plan = await AddGoalAsync(client, goal);

        Assert.Equal(["fhsaDeposits", "fhsaRoom", "rate.9", "tfsaRoom"], plan.Goal.Missing.Where(m => m.StopsThePlan).Select(m => m.Field).Order());
        Assert.Null(plan.Goal.TotalBeforeTax);
        Assert.Null(plan.CalculationId);
        Assert.Empty(plan.Steps);
        Assert.Empty(await SendAsync<List<GoalPlanVersionDto>>(client, HttpMethod.Get, $"/api/Goals/{plan.Goal.Id}/versions"));
    }

    [Fact]
    public async Task TheRoomIsNeverExceeded_FromYearToYear_AndTheGoalsShareIt()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        await SaveProfileAsync(client, 30m, fhsaDeposits: 16_000m);
        await AddAccountAsync(client, "FHSA", RegisteredPlan.Fhsa, 10_000m);
        await AddAccountAsync(client, "TFSA", RegisteredPlan.Tfsa, 20_000m);
        await SendAsync<SavingsLimitsDto>(client, HttpMethod.Put, "/api/SavingsLimits/2028", new { fhsa = 8_000, tfsa = 7_500, depositInsurance = 100_000 });
        var home = Goal("2032-06-01");
        home["firstHome"] = true;
        var car = Goal("2030-01-01", 1_000m, 50_000m);

        var plans = new[] { await AddGoalAsync(client, home), await AddGoalAsync(client, car) };
        plans[0] = await PlanAsync(client, plans[0].Goal.Id);

        decimal Sum(RegisteredPlan plan, int year) =>
            plans.SelectMany(p => p.Steps).Where(s => s.Plan == plan && s.Date.Year == year).Sum(s => s.Amount);
        // 10,000 in 2027; 8,000 in 2028; then 6,000 are left of the lifetime limit of 40,000.
        Assert.Equal([10_000m, 8_000m, 6_000m, 0m], Enumerable.Range(2027, 4).Select(year => Sum(RegisteredPlan.Fhsa, year)));
        Assert.Equal([20_000m, 7_500m, 7_500m], Enumerable.Range(2027, 3).Select(year => Sum(RegisteredPlan.Tfsa, year)));
        Assert.DoesNotContain(plans[1].Steps, step => step.Plan == RegisteredPlan.Fhsa);
        Assert.Contains(plans[0].Assumptions, text => text.Contains("from 2029 on are not known") && text.Contains("$7,500.00"));
    }

    [Fact]
    public async Task ARealGic_TakesThePlaceOfItsDeposit_AndEachOtherPlanIsKept()
    {
        await using var factory = FactoryOn("2027-01-15");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        await SaveProfileAsync(client, 30m);
        var account = await AddAccountAsync(client, "EQ TFSA", RegisteredPlan.Tfsa, 7_000m);
        var planned = await AddGoalAsync(client, Goal("2032-06-01"));
        Assert.Equal((new DateOnly(2027, 1, 15), 5_000m, 60), (planned.NextSteps[0].Date, planned.NextSteps[0].Amount, planned.NextSteps[0].TermMonths));

        var gic = await SendAsync<GicOutputDto>(client, HttpMethod.Post, $"/api/Goals/{planned.Goal.Id}/gics",
            Gic(account.Id, 5_000m, "2027-01-15", "2032-01-15", 4.10m));
        var plan = await PlanAsync(client, planned.Goal.Id);

        Assert.Equal(planned.Goal.Id, gic.GoalId);
        Assert.Equal((planned.TotalDeposited, planned.Steps.Count), (plan.TotalDeposited, plan.Steps.Count));
        Assert.Equal((gic.Id, 4.10m, (int?)null), (plan.Steps[0].GicId, plan.Steps[0].Rate, plan.Steps[0].TermMonths));
        Assert.Equal(new DateOnly(2027, 2, 1), plan.NextSteps[0].Date);
        // Its 5,000 used the room: 2,000 are left for February.
        Assert.Equal([(RegisteredPlan.Tfsa, 2_000m), (RegisteredPlan.None, 3_000m)], plan.NextSteps.Select(step => (step.Plan, step.Amount)));
        Assert.True(plan.Goal.TotalBeforeTax > planned.Goal.TotalBeforeTax);

        // An edit of the GIC by a client that does not know goals keeps the goal.
        var edited = await SendAsync<GicOutputDto>(client, HttpMethod.Put, $"/api/Gics/{gic.Id}", Gic(account.Id, 5_000m, "2027-01-15", "2032-01-15", 4.10m));
        Assert.Equal(planned.Goal.Id, edited.GoalId);

        var versions = await SendAsync<List<GoalPlanVersionDto>>(client, HttpMethod.Get, $"/api/Goals/{planned.Goal.Id}/versions");
        Assert.Equal([plan.CalculationId, planned.CalculationId], versions.Select(v => v.CalculationId));
        var kept = await SendAsync<GoalPlan>(client, HttpMethod.Get, $"/api/Goals/{planned.Goal.Id}/versions/{versions[1].Id}");
        Assert.Equal(planned.Goal.TotalAfterTax, kept.Goal.TotalAfterTax);
        Assert.Equal(planned.Steps.Count, kept.Steps.Count);

        await SendAsync<GicOutputDto>(client, HttpMethod.Put, $"/api/Gics/{gic.Id}/goal", new { goalId = (Guid?)null });
        Assert.DoesNotContain((await PlanAsync(client, planned.Goal.Id)).Steps, step => step.GicId is not null);
    }

    [Fact]
    public async Task ARenewal_StaysInTheGoal_AndItsMoneyCountsOnce()
    {
        await using var factory = FactoryOn("2027-07-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        var account = await AddAccountAsync(client, "EQ", RegisteredPlan.None);
        var goal = Goal("2028-07-01", 0m);
        goal["startAmount"] = 10_000m;
        var id = (await AddGoalAsync(client, goal)).Goal.Id;
        var first = await SendAsync<GicOutputDto>(client, HttpMethod.Post, $"/api/Goals/{id}/gics", Gic(account.Id, 10_000m, "2027-01-01", "2027-07-01", 3m));
        var before = await PlanAsync(client, id);
        // Part of the money stays in the notice account.
        var second = await SendAsync<GicOutputDto>(client, HttpMethod.Post, $"/api/Gics/{first.Id}/renew", Gic(account.Id, 10_000m, "2027-07-01", "2028-07-01", 4m));
        var after = await PlanAsync(client, id);

        Assert.Equal(id, second.GoalId);
        Assert.Equal((10_000m, 10_000m), (before.TotalDeposited, after.TotalDeposited));
        var interest = first.MaturityValue - 10_000m;
        Assert.Equal(10_400m + decimal.Round(interest * 1.03m, 2, MidpointRounding.AwayFromZero), after.Goal.TotalBeforeTax);
        Assert.Equal(after.Goal.TotalBeforeTax, after.TotalDeposited + after.TotalInterest);
    }

    [Fact]
    public async Task AGap_HasTheSmallestExtraDeposit_AndTheFirstLaterDateThatCloseIt()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        await SaveProfileAsync(client, 30m);
        var plan = await AddGoalAsync(client, Goal("2032-12-01"));
        var (extra, later) = (plan.ExtraMonthlyDeposit!.Value, plan.LaterPurchaseDate!.Value);

        async Task<decimal> GapAsync(decimal monthly, DateOnly purchase)
        {
            await SendAsync<GoalOutputDto>(client, HttpMethod.Put, $"/api/Goals/{plan.Goal.Id}", Goal(purchase.ToString("yyyy-MM-dd"), monthly));
            return (await PlanAsync(client, plan.Goal.Id)).Goal.Gap!.Value;
        }

        Assert.Equal(0m, await GapAsync(5_000m + extra, plan.Goal.PurchaseDate));
        Assert.True(await GapAsync(5_000m + extra - 1m, plan.Goal.PurchaseDate) > 0m);
        Assert.Equal(0m, await GapAsync(5_000m, later));
        Assert.True(await GapAsync(5_000m, later.AddMonths(-1)) > 0m);
    }

    [Fact]
    public async Task TheInsurance_WarnsAt95Percent_WithTheOtherGicsOfTheBank()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        var account = await AddAccountAsync(client, "EQ", RegisteredPlan.None);
        var small = Goal("2028-01-01", 5_000m);

        var plan = await AddGoalAsync(client, small);
        Assert.Null(Assert.Single(plan.Insurance).NearLimitOn);
        Assert.DoesNotContain(plan.Warnings, w => w.Code == "insurance");

        await SendAsync<GicOutputDto>(client, HttpMethod.Post, "/api/Gics", Gic(account.Id, 40_000m, "2027-01-01", "2028-01-01"));
        var near = Assert.Single((await PlanAsync(client, plan.Goal.Id)).Insurance);
        Assert.Equal((new DateOnly(2027, 11, 1), 100_000m), (near.NearLimitOn, near.Limit));
        Assert.Contains((await PlanAsync(client, plan.Goal.Id)).Warnings, w => w.Code == "insurance");
    }

    [Fact]
    public async Task PastDepositsWithoutAGic_AreNotCounted_ButTheNoticeAccountIs()
    {
        await using var factory = FactoryOn("2027-06-15");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);

        // May 1 had no time for a GIC of 3 months (to July 1); January to April had.
        var plan = await AddGoalAsync(client, Goal("2027-07-01"));

        Assert.Equal(10_000m, plan.TotalDeposited);
        Assert.All(plan.Steps, step => Assert.Equal(0, step.TermMonths));
        Assert.Contains("$20,000.00", Assert.Single(plan.Warnings, w => w.Code == "unrecordedDeposits").Message);
    }

    [Fact]
    public async Task AnArchivedGoal_StaysInTheList_AndFreesItsRoom()
    {
        await using var factory = FactoryOn("2027-01-01");
        var client = factory.CreateClient();
        await SaveRatesAsync(client);
        await AddAccountAsync(client, "TFSA", RegisteredPlan.Tfsa, 5_000m);
        var first = await AddGoalAsync(client, Goal("2028-01-01"));
        var second = await AddGoalAsync(client, Goal("2029-01-01"));
        Assert.Equal(RegisteredPlan.None, second.NextSteps.Single().Plan);
        var archived = Goal("2028-01-01");
        archived["archived"] = true;

        await SendAsync<GoalOutputDto>(client, HttpMethod.Put, $"/api/Goals/{first.Goal.Id}", archived);

        Assert.Equal(RegisteredPlan.Tfsa, (await PlanAsync(client, second.Goal.Id)).NextSteps.Single().Plan);
        Assert.True((await SendAsync<List<GoalOutputDto>>(client, HttpMethod.Get, "/api/Goals")).Single(g => g.Id == first.Goal.Id).Archived);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/Goals/{Guid.NewGuid()}/plan")).StatusCode);
    }

    [Fact]
    public async Task WrongInputs_AreRefused()
    {
        await using var factory = FactoryOn("2027-01-08");
        var client = factory.CreateClient();
        await RefusalAsync(client, HttpMethod.Post, "/api/Goals", Goal("2027-01-01"), "PurchaseDate");
        await RefusalAsync(client, HttpMethod.Post, "/api/Goals", Goal("2028-01-01", 0m), "MonthlyDeposit");
        await RefusalAsync(client, HttpMethod.Put, "/api/SavingsRates", new { issuer = "EQ", rates = new[] { new { termMonths = 7, rate = 3m } } }, "Rates[0].TermMonths");
        await RefusalAsync(client, HttpMethod.Put, "/api/SavingsRates",
            new { issuer = "EQ", effectiveDate = "2027-01-09", rates = new[] { new { termMonths = 6, rate = 3m } } }, "effectiveDate");
    }

    [Fact]
    public async Task ANewerRate_Wins_AndTheOlderOneComesBack()
    {
        await using var factory = FactoryOn("2027-01-08");
        var client = factory.CreateClient();
        await SaveRatesAsync(client, "2027-01-01", new() { [12] = 3m });
        await SaveRatesAsync(client, "2027-01-08", new() { [12] = 3.5m });
        var rate = Assert.Single(await SaveRatesAsync(client, "2027-01-08", new() { [12] = 3.6m }));
        Assert.Equal((3.6m, new DateOnly(2027, 1, 8)), (rate.Rate, rate.EffectiveDate));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/SavingsRates/{rate.Id}")).StatusCode);

        Assert.Equal(3m, Assert.Single(await SendAsync<List<SavingsRateOutputDto>>(client, HttpMethod.Get, "/api/SavingsRates")).Rate);
    }

    [Fact]
    public void TheBuffer_CountsBusinessDays() =>
        // Tuesday June 1, 2032: five business days before is Tuesday May 25.
        Assert.Equal(new DateOnly(2032, 5, 25), GoalPlanner.Deadline(new DateOnly(2032, 6, 1), 5));
}
