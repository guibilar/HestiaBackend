using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Hestia.Mcp.Tests;

/// <summary>Each tool, against the real host.</summary>
public class ToolTests(AssistantFixture hestia) : IClassFixture<AssistantFixture>
{
    private static readonly string[] Reports =
        ["net_worth", "accounts", "cash_flow", "budgets", "forecast", "subscriptions", "gics", "gic_returns", "gic_tax", "gic_insurance"];

    [Fact]
    public async Task EveryTool_Works_AndOnlyReads()
    {
        var tools = await hestia.Mcp.ListToolsAsync();
        var person = await hestia.AddAsync("/api/people", new { name = "Every Tool" });

        var document = await hestia.AddDocumentAsync("Every Tool Manual", "Manual");
        await AddGoalAsync("Every Tool Goal");

        Assert.Equal(22, tools.Count);
        foreach (var tool in tools)
        {
            Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint, tool.Name);
            switch (tool.Name)
            {
                case "search":
                    await hestia.CallAsync(tool.Name, new { words = "kettle" });
                    break;
                case "get_details":
                    await hestia.CallAsync(tool.Name, new { kind = "person", id = (string?)person["person"]!["id"] });
                    break;
                case "read_document":
                    Assert.Equal("Every Tool Manual", (string?)(await hestia.CallAsync(tool.Name, new { document }))["title"]);
                    Assert.Equal(document, (string?)(await hestia.CallAsync(tool.Name, new { document = "manual" }))["id"]);
                    Assert.Equal(document, (string?)(await hestia.CallAsync(tool.Name, new { document = "every tool" }))["id"]);
                    break;
                case "ladder_plan" or "next_step":
                    await hestia.CallAsync(tool.Name, new { goal = "every tool" });
                    break;
                case "calculate":
                    await hestia.CallAsync(tool.Name, new { expression = "1 + 1" });
                    break;
                case "project_investment":
                    await hestia.CallAsync(tool.Name, new { start_amount = 1000, annual_return_percent = 5, years = 1 });
                    break;
                case "finance_report":
                    foreach (var report in Reports)
                    {
                        await hestia.CallAsync(tool.Name, new { report });
                    }
                    break;
                default:
                    await hestia.CallAsync(tool.Name);
                    break;
            }
        }

        Assert.All(hestia.Requests, request =>
            Assert.True(request.Method == "GET" || request.Path is "/api/Transaction/Filter" or "/api/Reports/breakdown" or "/api/Budget/Filter",
                $"{request.Method} {request.Path}"));
        Assert.DoesNotContain(hestia.Requests, request => request.Status is 401 or 403);
    }

    [Fact]
    public async Task Spending_IsTheTotalOfHestia_ForTheWholeDaysOfThePeriod()
    {
        await AddPurchaseAsync("2024-02-01", "TOTALS GROCER 1", 10.25m, "Groceries");
        await AddPurchaseAsync("2024-02-29", "TOTALS GROCER 2", 20.50m, "Groceries");
        await AddPurchaseAsync("2024-02-15", "TOTALS CINEMA", 30m);
        await AddPurchaseAsync("2024-03-01", "TOTALS GROCER 3", 99m, "Groceries");

        var all = await hestia.CallAsync("spending_totals", new { from = "2024-02-01", to = "2024-02-29", merchant = "totals" });
        var groceries = await hestia.CallAsync("spending_totals", new { from = "2024-02-01", to = "2024-02-29", category = "groceries", merchant = "" });

        Assert.Equal(60.75m, (decimal)all["totals"]!["spending"]!);
        Assert.Equal(30.75m, (decimal)groceries["totals"]!["spending"]!);
        Assert.Equal("2024-02-01", (string?)all["from"]);
    }

    [Fact]
    public async Task Transactions_CanShowTheLargestFirst()
    {
        await AddPurchaseAsync("2023-05-02", "SORTED SMALL", 5m);
        await AddPurchaseAsync("2023-05-01", "SORTED LARGE", 500m);

        var byAmount = await hestia.CallAsync("list_transactions", new { from = "2023-05-01", to = "2023-05-31", text = "sorted", sort = "amount" });
        var byDate = await hestia.CallAsync("list_transactions", new { from = "2023-05-01", to = "2023-05-31", text = "sorted" });

        Assert.Equal("SORTED LARGE", (string?)byAmount["transactions"]!["items"]![0]!["description"]);
        // The direction is in the type, as the description of the tool says.
        Assert.Equal(500m, (decimal)byAmount["transactions"]!["items"]![0]!["amount"]!);
        Assert.Equal("Debit", (string?)byAmount["transactions"]!["items"]![0]!["transactionType"]);
        Assert.Equal("SORTED SMALL", (string?)byDate["transactions"]!["items"]![0]!["description"]);
    }

    [Fact]
    public async Task AnUnknownCategory_GivesTheModelTheNamesToUse()
    {
        var (text, isError) = await AssistantFixture.CallRawAsync(hestia.Mcp, "spending_totals", new { category = "Spaceships" });

        Assert.True(isError);
        Assert.Contains("Groceries", text);
    }

    [Fact]
    public async Task SearchThenDetails_FindsATask()
    {
        await hestia.AddAsync("/api/tasks", new { title = "Descale the samovar", notes = "Use vinegar", dueOn = "2020-01-01" });

        var found = await hestia.CallAsync("search", new { words = "samovar" });
        var hit = found["modules"]!.AsArray().Single(module => (string?)module!["module"] == "Tasks")!["hits"]![0]!;
        var task = await hestia.CallAsync("get_details", new { kind = "task", id = (string?)hit["id"] });
        var overdue = await hestia.CallAsync("list_tasks", new { due = "overdue" });

        Assert.Equal("Use vinegar", (string?)task["notes"]);
        Assert.Contains(overdue["items"]!.AsArray(), item => (string?)item!["title"] == "Descale the samovar");
    }

    [Fact]
    public async Task Journal_GivesTheWholeEntryOfADay_AndTheTimelineEndsOnTheDayAskedFor()
    {
        var text = string.Concat(Enumerable.Repeat("A long walk. ", 300)).Trim();
        (await hestia.Owner.PutAsJsonAsync("/api/journal/entries/2024-06-09", new { text })).EnsureSuccessStatusCode();

        var entry = await hestia.CallAsync("journal", new { day = "2024-06-09" });
        var timeline = await hestia.CallAsync("timeline", new { until = "2024-06-09", days = 2 });

        Assert.Equal(text, (string?)entry["text"]);
        Assert.Equal("2024-06-09", (string?)timeline["to"]);
        Assert.Contains("A long walk", timeline.ToJsonString());
    }

    [Fact]
    public async Task AWrongArgument_IsAnErrorThatTheModelCanRead()
    {
        var day = await AssistantFixture.CallRawAsync(hestia.Mcp, "calendar", new { from = "next week" });
        var missing = await AssistantFixture.CallRawAsync(hestia.Mcp, "get_details", new { kind = "task", id = Guid.NewGuid().ToString() });
        var refused = await AssistantFixture.CallRawAsync(hestia.Mcp, "documents", new { kind = "Spaceship" });

        Assert.True(day.IsError);
        Assert.Contains("2026-12-31", day.Text);
        Assert.True(missing.IsError);
        Assert.Contains("nothing with that id", missing.Text);
        Assert.True(refused.IsError);
        Assert.Contains("Hestia refused the request", refused.Text);
    }

    [Fact]
    public async Task ASavingsGoal_HasItsPlanPerYear_ItsGicsOfAYear_AndItsNextStep()
    {
        await AddGoalAsync("Cottage");
        (await hestia.Owner.PutAsJsonAsync("/api/SavingsRates", new
        {
            issuer = "Tool Bank",
            rates = new[] { 0, 3, 6, 9, 12, 24, 36, 48, 60 }.Select(term => new { termMonths = term, rate = 3m })
        })).EnsureSuccessStatusCode();

        var plan = await hestia.CallAsync("ladder_plan", new { goal = "cottage" });
        var step = await hestia.CallAsync("next_step", new { goal = "cottage" });
        var year = (int)plan["perYear"]![1]!["year"]!;
        var gics = await hestia.CallAsync("ladder_plan", new { goal = "cottage", year });
        var unknown = await AssistantFixture.CallRawAsync(hestia.Mcp, "next_step", new { goal = "spaceship" });

        Assert.Equal(16, ((string?)plan["calculationId"])!.Length);
        Assert.Equal((decimal)plan["goal"]!["totalBeforeTax"]!, plan["perYear"]!.AsArray().Sum(row => (decimal)row!["valueAtPurchase"]!));
        Assert.Equal(12, gics["gicsOfYear"]!.AsArray().Count);
        Assert.Equal((string?)plan["calculationId"], (string?)step["calculationId"]);
        Assert.Equal(60, (int)step["nextSteps"]![0]!["termMonths"]!);
        // No tax rate is entered, so the tool asks for it.
        Assert.Contains("marginal tax rate", step["missing"]!.ToJsonString());
        Assert.True(unknown.IsError);
        Assert.Contains("Cottage", unknown.Text);
    }

    private Task AddGoalAsync(string name)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return hestia.AddAsync("/api/Goals", new
        {
            name, targetAmount = 400_000, purchaseDate = today.AddYears(6), monthlyDeposit = 5_000, firstDepositDate = today, issuer = "Tool Bank"
        });
    }

    private async Task AddPurchaseAsync(string date, string description, decimal amount, string? category = null)
    {
        var accounts = await hestia.Owner.GetFromJsonAsync<JsonArray>("/api/Accounts");
        var categories = await hestia.Owner.GetFromJsonAsync<JsonArray>("/api/Categories");
        await hestia.AddAsync("/api/Transaction", new
        {
            date,
            description,
            amount,
            transactionType = "Debit",
            accountId = (string?)accounts!.First(account => (string?)account!["type"] == "Chequing")!["id"],
            categoryId = category is null ? null : (string?)categories!.Single(row => (string?)row!["name"] == category)!["id"]
        });
    }
}
