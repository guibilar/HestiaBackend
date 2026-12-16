using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Auth;
using Hestia.Platform.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The reports: the dashboard graphs, the cash flow, the net worth, the forecast, the reviews, and the breakdown of a list.</summary>
public static class ReportEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var reports = finance.MapGroup("/Reports");

        reports.MapGet("/recurring", (IInsightService service, CancellationToken cancellationToken) => service.GetRecurringAsync(cancellationToken))
            .WithName("GetRecurringReport")
            .WithSummary("Payments that come again and again (subscriptions, bills, rent): what they cost, when the next is due, price changes.");

        reports.MapGet("/forecast", (IForecastService service, CancellationToken cancellationToken) => service.GetForecastAsync(cancellationToken))
            .WithName("GetSpendingForecast")
            .WithSummary("Where this month's spending is heading, the recurring payments still due, and each monthly and yearly budget.");

        reports.MapGet("/uncategorised", (IInsightService service, CancellationToken cancellationToken) => service.GetUncategorisedAsync(cancellationToken))
            .WithName("GetUncategorisedReport")
            .WithSummary("Merchants whose spending is left in Other because no rule names them, each with a keyword for a rule.");

        reports.MapGet("/unmatched-transfers", async (bool? includeChecked, IInsightService service, CancellationToken cancellationToken) =>
                (await service.GetUnmatchedTransfersAsync(includeChecked ?? false, cancellationToken)).ToOutput())
            .WithName("GetUnmatchedTransfers")
            .WithSummary("Transfers with no other side: no row of the same amount, in the other direction, on another account, within a few days.")
            .WithDescription(
                "A statement not imported yet, a row that is no transfer, or money to an account that Hestia doesn't track. The ones marked " +
                "as checked are left out unless includeChecked is true. Each can carry a possible match: a row that fits but isn't a transfer.");

        reports.MapGet("/review", (int? year, int? month, IReviewService service, CancellationToken cancellationToken) =>
            {
                if (year is null && month is not null)
                {
                    throw new InvalidInputException("year", "Choose the month's year too.");
                }
                return service.GetReviewAsync(year, month, cancellationToken);
            })
            .WithName("GetReviewReport")
            .WithSummary("A month (year and month) or a year (year alone) looked back on, against the one before; the last complete month without either.");

        reports.MapGet("/monthly-categorized-graph", (IReportService service, CancellationToken cancellationToken) =>
                service.GenerateMonthlySpendCategorizedGraphDataAsync(cancellationToken))
            .WithName("GetMonthlyCategorizedGraph")
            .WithSummary("The spending of each month, by category.");

        reports.MapGet("/current-month-categorized-graph", (IReportService service, CancellationToken cancellationToken) =>
                service.GenerateCurrentMonthCategorizedGraphDataAsync(cancellationToken))
            .WithName("GetCurrentMonthCategorizedGraph")
            .WithSummary("The spending of the current month, by category.");

        reports.MapPost("/breakdown", (TransactionBreakdownInputDto input, IReportService service, CancellationToken cancellationToken) =>
                service.GenerateBreakdownAsync(input, cancellationToken))
            .ReadOnlyQuery()
            .WithName("GetTransactionBreakdown")
            .WithSummary("Totals for the transactions that the list's criteria pick, and how they spread over periods.")
            .WithDescription(
                "The periods are weeks, months, quarters or years (running totals included), with the merchants the spending went to.");

        reports.MapPost("/merchants", (MerchantsInputDto input, IReportService service, CancellationToken cancellationToken) =>
                service.GetMerchantsAsync(input, cancellationToken))
            .ReadOnlyQuery()
            .WithName("ListMerchantTotals")
            .WithSummary("A page of the merchants the list's criteria spent at, largest first: the breakdown's top ones, and the rest.");

        reports.MapGet("/cash-flow", (IReportService service, CancellationToken cancellationToken) => service.GenerateCashFlowReportAsync(cancellationToken))
            .WithName("GetCashFlowReport")
            .WithSummary("Income, spending, what was left over and how the savings accounts changed, per month of the current year.");

        reports.MapGet("/gic-ladder", (IGicService service, CancellationToken cancellationToken) => service.GetLadderAsync(cancellationToken))
            .WithName("GetGicLadder")
            .WithSummary("The GICs that are not matured, by maturity date, with the totals and what matures in each year.");

        reports.MapGet("/gic-events", (DateOnly? from, DateOnly? to, IGicService service, CancellationToken cancellationToken) =>
                service.GetEventsAsync(from, to, cancellationToken))
            .WithName("GetGicEvents")
            .WithSummary("What the issuers of the GICs pay from a day to a day (both included): interest payments and maturities.")
            .WithDescription("Without `from`: from today. Without `to`: to one year after the first day.");

        reports.MapGet("/gic-tax", (int? year, IGicService service, CancellationToken cancellationToken) =>
                service.GetTaxAsync(year, cancellationToken))
            .WithName("GetGicTax")
            .WithSummary("The GIC interest that is income of a calendar year, by the Canadian rules (default: this year).")
            .WithDescription(
                "Paid-out interest counts in the year it is paid; other interest on each anniversary of the start (annual " +
                "accrual) and at maturity. Interest in a TFSA, RRSP or FHSA is listed apart, as not taxable.");

        reports.MapGet("/gic-insurance", (IGicService service, CancellationToken cancellationToken) =>
                service.GetInsuranceAsync(cancellationToken))
            .WithName("GetGicInsurance")
            .WithSummary("The GICs that are not matured, by issuer and registered plan, against the CDIC limit of 100,000 dollars.");

        reports.MapGet("/gic-returns", (IGicService service, CancellationToken cancellationToken) =>
                service.GetReturnsAsync(cancellationToken))
            .WithName("GetGicReturns")
            .WithSummary("What the GICs earned a year (XIRR), the inflation of the same time, and the real return, all together and for each GIC.")
            .WithDescription(
                "The money in is the principal on the start date; the money out is each payment up to today and what an active " +
                "GIC is worth today. The real return values each amount in the money of the last day, by the CPI of Canada " +
                "(/api/Inflation). A month after the last CPI value uses that value.");

        reports.MapGet("/net-worth", (INetWorthService service, CancellationToken cancellationToken) => service.GetAsync(cancellationToken))
            .WithName("GetNetWorthReport")
            .WithSummary("What every account holds or owes today and at the end of each of the last twelve months, and the total.");
    }
}
