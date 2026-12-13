using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The CPI of Canada that the real returns of the GICs use: from the Bank of Canada, and months entered by hand.</summary>
public static class InflationEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var inflation = finance.MapGroup("/Inflation");

        inflation.MapGet("", (IInflationService service, CancellationToken cancellationToken) => service.GetAsync(cancellationToken))
            .WithName("GetInflation")
            .WithSummary("The CPI by month, newest first, with the inflation of 12 months and the last read of the Bank of Canada.");

        inflation.MapPost("/refresh", (IInflationService service, CancellationToken cancellationToken) => service.RefreshAsync(cancellationToken))
            .WithName("RefreshInflation")
            .WithSummary("Reads the CPI from the Bank of Canada now (the host also reads it each day).")
            .WithDescription("When the read fails, `lastError` says why and the stored months stay.");

        inflation.MapPut("/{month}", (DateOnly month, PriceIndexInputDto value, IInflationService service, CancellationToken cancellationToken) =>
                service.SetAsync(month, value, cancellationToken))
            .WithName("SetInflationMonth")
            .WithSummary("Enters the CPI of a month that the Bank of Canada has not published.")
            .WithDescription(
                "`month` is a day of the month (2026-11-01). A month that the bank published cannot be changed (409). When the " +
                "bank publishes the month, its value replaces the value entered.");

        inflation.MapDelete("/{month}", async Task<NoContent> (DateOnly month, IInflationService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(month, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteInflationMonth")
            .WithSummary("Deletes the CPI of a month that was entered by hand (409 for a value of the bank).");
    }
}
