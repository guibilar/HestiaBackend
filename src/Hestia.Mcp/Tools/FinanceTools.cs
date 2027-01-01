using System.ComponentModel;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Hestia.Mcp.Tools;

[JsonConverter(typeof(JsonStringEnumConverter<FinanceReport>))]
public enum FinanceReport
{
    [JsonStringEnumMemberName("net_worth")] NetWorth,
    [JsonStringEnumMemberName("accounts")] Accounts,
    [JsonStringEnumMemberName("cash_flow")] CashFlow,
    [JsonStringEnumMemberName("budgets")] Budgets,
    [JsonStringEnumMemberName("forecast")] Forecast,
    [JsonStringEnumMemberName("subscriptions")] Subscriptions,
    [JsonStringEnumMemberName("gics")] Gics,
    [JsonStringEnumMemberName("gic_returns")] GicReturns,
    [JsonStringEnumMemberName("gic_tax")] GicTax,
    [JsonStringEnumMemberName("gic_insurance")] GicInsurance
}

/// <summary>Questions about money. Hestia calculates every total.</summary>
[McpServerToolType]
public sealed class FinanceTools(HestiaClient hestia)
{
    [McpServerTool(Name = "spending_totals", ReadOnly = true, OpenWorld = false)]
    [Description("Total spending and income for a period, per week, month, quarter, or year, with the top merchants. "
        + "Use it for 'how much did I spend (on groceries) (at Costco) last month?'. For all categories side by side, use month_review.")]
    public async Task<string> SpendingTotals(
        [Description("One of: " + Arguments.Periods + ". Default: this_month.")] string? period = null,
        [Description("First day, yyyy-MM-dd. Use from and to only when no period fits.")] string? from = null,
        [Description("Last day (included), yyyy-MM-dd.")] string? to = null,
        [Description("Only this category, by name, for example Groceries.")] string? category = null,
        [Description("Only descriptions that contain this text, for example a store name.")] string? merchant = null,
        [Description("week, month, quarter, or year. Default: month.")] string? group_by = null,
        CancellationToken cancellationToken = default)
    {
        var (start, end) = Arguments.Range(period, from, to, hestia.Today, "this_month");
        var interval = (Arguments.Optional(group_by) ?? "month").ToLowerInvariant() switch
        {
            "week" => "Week",
            "month" => "Month",
            "quarter" => "Quarter",
            "year" => "Year",
            var other => throw new McpException($"group_by '{other}' is not known. Use week, month, quarter, or year.")
        };
        var totals = await hestia.QueryAsync(HestiaClient.TransactionBreakdown, new
        {
            interval,
            description = Arguments.Optional(merchant),
            categoryId = await CategoryIdAsync(category, cancellationToken),
            startDate = start,
            endDate = end
        }, cancellationToken);
        return Result(new JsonObject { ["from"] = Iso(start), ["to"] = Iso(end), ["totals"] = totals });
    }

    [McpServerTool(Name = "month_review", ReadOnly = true, OpenWorld = false)]
    [Description("One month or one year of spending: the total of each category against the month or year before, income, top merchants, "
        + "and the biggest purchase. Without year and month: the last complete month.")]
    public async Task<string> MonthReview(
        [Description("The year, for example 2026.")] int? year = null,
        [Description("The month, 1 to 12. Leave it out for the whole year.")] int? month = null,
        CancellationToken cancellationToken = default) =>
        Result(await hestia.GetAsync("api/Reports/review", cancellationToken, ("year", year), ("month", month)));

    [McpServerTool(Name = "list_transactions", ReadOnly = true, OpenWorld = false)]
    [Description("Single transactions, newest first: purchases, pay, and transfers. Amounts are positive: "
        + "transactionType Debit is money out, and Credit is money in. "
        + "Never add these rows up: spending_totals gives the totals.")]
    public async Task<string> ListTransactions(
        [Description("One of: " + Arguments.Periods + ". Default: last_30_days.")] string? period = null,
        [Description("First day, yyyy-MM-dd. Use from and to only when no period fits.")] string? from = null,
        [Description("Last day (included), yyyy-MM-dd.")] string? to = null,
        [Description("Only descriptions that contain this text, for example a store name.")] string? text = null,
        [Description("Only this category, by name.")] string? category = null,
        [Description("Only this account, by name.")] string? account = null,
        [Description("Only one of: Spending, Refund, Income, Transfer.")] string? flow = null,
        [Description("date (newest first) or amount (largest first). Default: date.")] string? sort = null,
        [Description("The page, from 1. Each page has 25 rows.")] int page = 1,
        CancellationToken cancellationToken = default)
    {
        var (start, end) = Arguments.Range(period, from, to, hestia.Today, "last_30_days");
        var byAmount = Arguments.Optional(sort)?.Equals("amount", StringComparison.OrdinalIgnoreCase) == true;
        var accountId = Arguments.Optional(account) is null
            ? null
            : Arguments.IdOfName(await hestia.GetAsync("api/Accounts", cancellationToken), account, "account");
        var rows = await hestia.QueryAsync(HestiaClient.TransactionFilter, new
        {
            description = Arguments.Optional(text),
            categoryId = await CategoryIdAsync(category, cancellationToken),
            accountId,
            flow = Arguments.Optional(flow),
            startDate = start,
            endDate = end,
            sortBy = byAmount ? "Amount" : "Date",
            sortDirection = "Descending",
            page = Math.Max(page, 1),
            pageSize = 25
        }, cancellationToken);
        return Result(new JsonObject { ["from"] = Iso(start), ["to"] = Iso(end), ["transactions"] = rows });
    }

    [McpServerTool(Name = "finance_report", ReadOnly = true, OpenWorld = false)]
    [Description("""
        One report about the money of the user:
        net_worth (what every account holds or owes, and the last 12 months), accounts (balances and contribution room),
        cash_flow (income, spending, and savings per month of this year), budgets (limits and what is left),
        forecast (where this month's spending is heading, and the payments still due), subscriptions (recurring payments,
        next dates, and costs), gics (GICs by maturity date), gic_returns (yearly and real return),
        gic_tax (taxable GIC interest), gic_insurance (the CDIC limit per issuer).
        """)]
    public async Task<string> Report(
        [Description("The report.")] FinanceReport report,
        [Description("The calendar year, only for gic_tax. Default: this year.")] int? year = null,
        CancellationToken cancellationToken = default) =>
        Result(await (report switch
        {
            FinanceReport.NetWorth => hestia.GetAsync("api/Reports/net-worth", cancellationToken),
            FinanceReport.Accounts => hestia.GetAsync("api/Accounts", cancellationToken),
            FinanceReport.CashFlow => hestia.GetAsync("api/Reports/cash-flow", cancellationToken),
            FinanceReport.Budgets => hestia.QueryAsync(HestiaClient.BudgetFilter, new { page = 1, pageSize = 50 }, cancellationToken),
            FinanceReport.Forecast => hestia.GetAsync("api/Reports/forecast", cancellationToken),
            FinanceReport.Subscriptions => hestia.GetAsync("api/subscriptions", cancellationToken),
            FinanceReport.Gics => hestia.GetAsync("api/Reports/gic-ladder", cancellationToken),
            FinanceReport.GicReturns => hestia.GetAsync("api/Reports/gic-returns", cancellationToken),
            FinanceReport.GicTax => hestia.GetAsync("api/Reports/gic-tax", cancellationToken, ("year", year)),
            FinanceReport.GicInsurance => hestia.GetAsync("api/Reports/gic-insurance", cancellationToken),
            _ => throw new McpException("This report is not known.")
        }));

    private async Task<string?> CategoryIdAsync(string? category, CancellationToken cancellationToken) =>
        Arguments.Optional(category) is null
            ? null
            : Arguments.IdOfName(await hestia.GetAsync("api/Categories", cancellationToken), category, "category");

    private static string? Iso(DateOnly? day) => day?.ToString("O");

    private string Result(JsonNode? result) => ToolResult.Of(hestia.Today, result);
}
