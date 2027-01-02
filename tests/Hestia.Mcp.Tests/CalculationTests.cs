using System.Globalization;
using ModelContextProtocol;

namespace Hestia.Mcp.Tests;

/// <summary>The calculations that the model must not do itself.</summary>
public class CalculationTests(AssistantFixture hestia) : IClassFixture<AssistantFixture>
{
    [Theory]
    [InlineData("0.1 + 0.2", "0.3")]
    [InlineData("2 + 3 * 4", "14")]
    [InlineData("(2 + 3) * 4", "20")]
    [InlineData("10 - 4 - 3", "3")]
    [InlineData("100 / 10 / 2", "5")]
    [InlineData("-2^2", "-4")]
    [InlineData("2^3^2", "512")]
    [InlineData("2^-2", "0.25")]
    [InlineData("3 * -(1.5 - 2)", "1.5")]
    [InlineData("1.05^10", "1.628894626777441406250")]
    [InlineData("999999999.99 * 3", "2999999999.97")]
    public void Expressions(string expression, string expected) =>
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Expression.Calculate(expression));

    [Theory]
    [InlineData("")]
    [InlineData("1,000 + 1")]
    [InlineData("5% * 100")]
    [InlineData("$5")]
    [InlineData("(1 + 2")]
    [InlineData("1 2")]
    [InlineData("1.2.3")]
    [InlineData("1 / 0")]
    [InlineData("0^-1")]
    [InlineData("10^40")]
    [InlineData("(0-8)^0.5")]
    [InlineData("System.Exit")]
    public void AWrongExpression_IsRefused(string expression) =>
        Assert.Throws<McpException>(() => Expression.Calculate(expression));

    [Fact]
    public void ADeepExpression_IsRefused() =>
        Assert.Throws<McpException>(() => Expression.Calculate(new string('(', 400) + "1" + new string(')', 400)));

    // The expected amounts are from the closed formulas, calculated with 50 digits outside of this code.
    [Theory]
    [InlineData(10_000, 5, 120, 0, 1, "16288.95", "10000.00")]
    [InlineData(10_000, 5, 120, 0, 12, "16470.09", "10000.00")]
    [InlineData(10_000, 5, 120, 0, 2, "16386.16", "10000.00")]
    [InlineData(10_000, 7, 300, 500, 1, "445795.27", "160000.00")]
    [InlineData(0, 6, 360, 250, 12, "251128.76", "90000.00")]
    [InlineData(1_000, 5, 18, 0, 1, "1075.93", "1000.00")]
    [InlineData(1_000, -10, 24, 0, 1, "810.00", "1000.00")]
    [InlineData(1_000, 0, 12, 100, 1, "2200.00", "2200.00")]
    public void Projections(int start, int rate, int months, int monthly, int perYear, string final, string paidIn)
    {
        var projection = Projection.Of(start, rate, months, monthly, perYear, null);

        Assert.Equal(final, projection.FinalAmount.ToString("F2", CultureInfo.InvariantCulture));
        Assert.Equal(paidIn, projection.PaidIn.ToString("F2", CultureInfo.InvariantCulture));
        // The table and the totals agree to the cent.
        Assert.Equal(projection.FinalAmount, projection.PaidIn + projection.Growth);
        Assert.Equal(projection.Growth, projection.Years.Sum(year => year.Growth));
        Assert.Equal(projection.FinalAmount, projection.Years[^1].Balance);
        Assert.Equal((months + 11) / 12, projection.Years.Count);
    }

    [Fact]
    public void Inflation_GivesTheValueInTodaysMoney()
    {
        Assert.Equal(10_000m, Projection.Of(10_000, 3, 120, 0, 1, 3).InTodaysMoney);
        Assert.Equal(13362.61m, Projection.Of(10_000, 5, 120, 0, 1, 2).InTodaysMoney);
        Assert.Null(Projection.Of(10_000, 5, 120, 0, 1, null).InTodaysMoney);
    }

    [Fact]
    public async Task TheTools_GiveTheExactFigures()
    {
        var sum = await hestia.CallAsync("calculate", new { expression = "(1250.75 - 980.20) / 980.20 * 100" });
        var growth = await hestia.CallAsync("project_investment",
            new { start_amount = 10000, annual_return_percent = 5, years = 10, compounding = "month", inflation_percent = 2 });

        Assert.Equal(27.60m, (decimal)sum["toCents"]!);
        Assert.Equal(16470.09m, (decimal)growth["finalAmount"]!);
        Assert.Equal(6470.09m, (decimal)growth["growth"]!);
        Assert.Equal(10, growth["perYear"]!.AsArray().Count);
        Assert.Equal(5m, (decimal)growth["assumptions"]!["annualReturnPercent"]!);
    }

    [Fact]
    public async Task AWrongArgument_IsAnErrorThatTheModelCanRead()
    {
        var percent = await AssistantFixture.CallRawAsync(hestia.Mcp, "calculate", new { expression = "5% * 100" });
        var rate = await AssistantFixture.CallRawAsync(hestia.Mcp, "project_investment",
            new { start_amount = 1, annual_return_percent = 500, years = 1 });
        var time = await AssistantFixture.CallRawAsync(hestia.Mcp, "project_investment",
            new { start_amount = 1, annual_return_percent = 5, years = 0 });
        var huge = await AssistantFixture.CallRawAsync(hestia.Mcp, "project_investment",
            new { start_amount = 1000, annual_return_percent = 100, years = 100 });

        Assert.All([percent, rate, time, huge], result => Assert.True(result.IsError));
        Assert.Contains("0.05", percent.Text);
        Assert.Contains("Write 5 for 5%", rate.Text);
        Assert.Contains("1 month", time.Text);
        Assert.Contains("too large", huge.Text);
    }
}
