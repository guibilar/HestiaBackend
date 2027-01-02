using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>GICs: fixed-rate certificates, with the value that their interest rule gives on each day.</summary>
public static class GicEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var gics = finance.MapGroup("/Gics");

        gics.MapGet("", (IGicService service, CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken))
            .WithName("ListGics")
            .WithSummary("All GICs, matured ones included, by maturity date, with their value and interest today.");

        gics.MapPost("", async Task<Created<GicOutputDto>> (GicInputDto gic, IGicService service, CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, await service.AddAsync(gic, cancellationToken: cancellationToken)))
            .WithName("AddGic")
            .WithSummary("Adds a GIC to a savings or investment account.");

        gics.MapPut("/{id:guid}", (Guid id, GicInputDto gic, IGicService service, CancellationToken cancellationToken) =>
                service.UpdateAsync(id, gic, cancellationToken))
            .WithName("UpdateGic")
            .WithSummary("Replaces the terms of a GIC.");

        gics.MapPost("/{id:guid}/renew", async Task<Created<GicOutputDto>> (Guid id, GicInputDto gic, IGicService service,
                CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, await service.RenewAsync(id, gic, cancellationToken)))
            .WithName("RenewGic")
            .WithSummary("Adds the GIC that renews this one: the money goes into the new GIC at maturity.")
            .WithDescription(
                "The body is the new GIC. It starts on the maturity date of the renewed GIC, or later. A GIC has at most one " +
                "renewal (409).");

        gics.MapPost("/{id:guid}/cash-out", (Guid id, GicCashOutInputDto? cashOut, IGicService service, CancellationToken cancellationToken) =>
                service.CashOutAsync(id, cashOut ?? new GicCashOutInputDto(), cancellationToken))
            .WithName("CashOutGic")
            .WithSummary("Records that a cashable GIC was cashed before its maturity (default, or without a body: today).")
            .WithDescription(
                "The day is after the start, before the maturity date, and not after today. From that day on the GIC is paid " +
                "out: its amounts are the ones of a term that ends on that day, and its cash account gets the money on that " +
                "day. 409 for a GIC that is not cashable, was cashed already, or has a renewal.");

        gics.MapDelete("/{id:guid}/cash-out", (Guid id, IGicService service, CancellationToken cancellationToken) =>
                service.UndoCashOutAsync(id, cancellationToken))
            .WithName("UndoGicCashOut")
            .WithSummary("Takes back the cash out of a GIC: it runs to its maturity date again.")
            .WithDescription("409 when its renewal starts before the maturity date.");

        gics.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IGicService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteGic")
            .WithSummary("Deletes a GIC.");

        gics.MapPost("/ladder-preview", (GicLadderPreviewInputDto ladder, IGicService service) => service.PreviewLadder(ladder))
            .ReadOnlyQuery()
            .WithName("PreviewGicLadder")
            .WithSummary("A ladder to try before buying: one amount split equally over the rungs. Nothing is stored.");
    }
}
