using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Hestia.Mcp.Tools;

/// <summary>The savings goals with their GIC plans. Hestia calculates each figure and stores nothing.</summary>
[McpServerToolType]
public sealed class GoalTools(HestiaClient hestia)
{
    private const string GoalArgument = "The name or a part of it, or the id from savings_goals. Not needed when there is only one goal.";

    [McpServerTool(Name = "savings_goals", ReadOnly = true, OpenWorld = false)]
    [Description("The savings goals: the target amount, the purchase date, the monthly deposit, the totals of the plan, and the gap. "
        + "missing has the values that Hestia needs: ask the user for them, and never fill them with a guess. Also the tax rate and the yearly limits.")]
    public async Task<string> SavingsGoals(CancellationToken cancellationToken = default) => Result(new JsonObject
    {
        ["goals"] = await hestia.GetAsync("/api/Goals", cancellationToken),
        ["profile"] = await hestia.GetAsync("/api/SavingsProfile", cancellationToken),
        ["limits"] = await hestia.GetAsync("/api/SavingsLimits", cancellationToken)
    });

    [McpServerTool(Name = "savings_rates", ReadOnly = true, OpenWorld = false)]
    [Description("The GIC and notice account rates that the user entered, per bank, with the date. termMonths 0 is the notice account. "
        + "stale: more than 7 days old, so the user must check the rate before a purchase.")]
    public async Task<string> SavingsRates(CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("/api/SavingsRates", cancellationToken));

    [McpServerTool(Name = "ladder_plan", ReadOnly = true, OpenWorld = false)]
    [Description("The GIC plan of a savings goal: the totals before and after tax, the gap with the two ways to close it, the warnings, "
        + "the assumptions, and the deposits per year. Give a year for its single GICs. Show the calculationId with every figure from it.")]
    public async Task<string> LadderPlan(
        [Description(GoalArgument)] string? goal = null,
        [Description("The GICs bought in this calendar year, for example 2028.")] int? year = null,
        CancellationToken cancellationToken = default)
    {
        var plan = await PlanAsync(goal, cancellationToken);
        var steps = plan["steps"]!.AsArray();
        plan.Remove("steps");
        plan.Remove("nextSteps");
        if (year is { } only)
        {
            plan["gicsOfYear"] = new JsonArray([.. steps.Where(step => YearOf(step!) == only).Select(step => step!.DeepClone())]);
        }
        else
        {
            plan["perYear"] = new JsonArray([.. steps.GroupBy(step => YearOf(step!)).Select(group => new JsonObject
            {
                ["year"] = group.Key,
                ["gics"] = group.Count(),
                ["amount"] = group.Sum(step => (decimal)step!["amount"]!),
                ["valueAtPurchase"] = group.Sum(step => (decimal)step!["valueAtPurchase"]!)
            })]);
        }
        return Result(plan);
    }

    [McpServerTool(Name = "next_step", ReadOnly = true, OpenWorld = false)]
    [Description("What to buy with the next monthly deposit of a savings goal: the account, the term, the amount, and the maturity date. "
        + "More than one row: the deposit is split over accounts. Tell the user the warnings first. You cannot buy anything.")]
    public async Task<string> NextStep([Description(GoalArgument)] string? goal = null, CancellationToken cancellationToken = default)
    {
        var plan = await PlanAsync(goal, cancellationToken);
        return Result(new JsonObject
        {
            ["goal"] = plan["goal"]!["name"]!.DeepClone(),
            ["calculationId"] = plan["calculationId"]?.DeepClone(),
            ["nextSteps"] = plan["nextSteps"]!.DeepClone(),
            ["warnings"] = plan["warnings"]!.DeepClone(),
            ["missing"] = plan["goal"]!["missing"]!.DeepClone()
        });
    }

    private async Task<JsonObject> PlanAsync(string? goal, CancellationToken cancellationToken)
    {
        var all = (await hestia.GetAsync("/api/Goals", cancellationToken))!.AsArray();
        var open = all.Where(row => !(bool)row!["archived"]!).ToList();
        var asked = string.IsNullOrWhiteSpace(goal) ? null : goal.Trim();
        var found = asked is null ? open
            : all.Where(row => Same((string?)row!["id"], asked) || Same((string?)row["name"], asked)).ToList() is { Count: > 0 } exact ? exact
            : open.Where(row => ((string)row!["name"]!).Contains(asked, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count != 1)
        {
            throw new McpException(all.Count == 0
                ? "There is no savings goal. The user can add one in Hestia."
                : $"{(found.Count == 0 ? "No goal has that name." : "More than one goal matches.")} "
                  + $"Use one of these names: {string.Join(", ", (found.Count == 0 ? all.ToList() : found).Select(row => (string?)row!["name"]))}.");
        }
        return (await hestia.GetAsync($"/api/Goals/{(string?)found[0]!["id"]}/plan", cancellationToken))!.AsObject();
    }

    private static bool Same(string? value, string asked) => string.Equals(value, asked, StringComparison.OrdinalIgnoreCase);

    private static int YearOf(JsonNode step) => DateOnly.Parse((string)step["date"]!, CultureInfo.InvariantCulture).Year;

    private string Result(JsonNode? result) => ToolResult.Of(hestia.Today, result);
}
