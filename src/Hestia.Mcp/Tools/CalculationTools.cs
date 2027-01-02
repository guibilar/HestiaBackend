using System.ComponentModel;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Hestia.Mcp.Tools;

/// <summary>Exact calculations. A model only estimates them, and its figures look right when they are wrong.</summary>
[McpServerToolType]
public sealed class CalculationTools(HestiaClient hestia)
{
    [McpServerTool(Name = "calculate", ReadOnly = true, OpenWorld = false)]
    [Description("An exact calculator. Use it for every calculation that no other tool did: differences, percentages, shares, averages. "
        + "For example, 12% of 850.40 is 850.40 * 0.12. For the growth of money over time, use project_investment.")]
    public string Calculate(
        [Description("Numbers, + - * / ^ and parentheses, for example: (1250.75 - 980.20) / 980.20 * 100. "
            + "No currency or percent signs, and no thousands separators.")] string expression)
    {
        var value = Expression.Calculate(expression);
        return Result(new JsonObject
        {
            ["expression"] = expression,
            ["exact"] = value,
            ["toCents"] = decimal.Round(value, 2, MidpointRounding.AwayFromZero)
        });
    }

    [McpServerTool(Name = "project_investment", ReadOnly = true, OpenWorld = false)]
    [Description("What an investment or savings can grow to at a constant yearly return, with an optional amount added each month: "
        + "the final amount, the growth, and a table per year. Use it for every 'what if I invest' question. "
        + "It is an example with an assumed return, not a forecast. For more scenarios, call it one time for each return. "
        + "For GICs that the user holds, finance_report has the maturity values.")]
    public string ProjectInvestment(
        [Description("The amount at the start, for example 10000. Use 0 for none.")] decimal start_amount,
        [Description("The assumed return per year in percent: 5 is 5%.")] decimal annual_return_percent,
        [Description("The number of full years, 0 to 100.")] int years,
        [Description("More months after the full years, 0 to 11. Default: 0.")] int months = 0,
        [Description("The amount added at the end of each month. Default: 0.")] decimal monthly_contribution = 0,
        [Description("How often the return is added: year, half_year, quarter, or month. Default: year.")] string? compounding = null,
        [Description("The assumed inflation per year in percent, to get the value in today's money. Leave it out if it is not needed.")]
        decimal? inflation_percent = null)
    {
        if (years is < 0 or > Projection.MaxYears || months is < 0 or > 11)
        {
            throw new McpException($"years must be 0 to {Projection.MaxYears}, and months must be 0 to 11.");
        }
        var period = (Arguments.Optional(compounding) ?? "year").ToLowerInvariant();
        var perYear = period switch
        {
            "year" => 1,
            "half_year" => 2,
            "quarter" => 4,
            "month" => 12,
            _ => throw new McpException($"compounding '{compounding}' is not known. Use year, half_year, quarter, or month.")
        };
        var projection = Projection.Of(
            start_amount, annual_return_percent, (years * 12) + months, monthly_contribution, perYear, inflation_percent);
        return Result(new JsonObject
        {
            ["assumptions"] = new JsonObject
            {
                ["startAmount"] = start_amount,
                ["annualReturnPercent"] = annual_return_percent,
                ["years"] = years,
                ["months"] = months,
                ["monthlyContribution"] = monthly_contribution,
                ["compounding"] = period,
                ["inflationPercent"] = inflation_percent,
                ["note"] = "The same return every year, before tax and fees. A real return changes, and it can be negative."
            },
            ["finalAmount"] = projection.FinalAmount,
            ["paidIn"] = projection.PaidIn,
            ["growth"] = projection.Growth,
            ["finalAmountInTodaysMoney"] = projection.InTodaysMoney,
            ["perYear"] = new JsonArray([.. projection.Years.Select(year => new JsonObject
            {
                ["year"] = year.Year,
                ["paidIn"] = year.PaidIn,
                ["growthInYear"] = year.Growth,
                ["balance"] = year.Balance
            })])
        });
    }

    private string Result(JsonNode result) => ToolResult.Of(hestia.Today, result);
}
