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
                TypedResults.Created((string?)null, await service.AddAsync(gic, cancellationToken)))
            .WithName("AddGic")
            .WithSummary("Adds a GIC to a savings or investment account.");

        gics.MapPut("/{id:guid}", (Guid id, GicInputDto gic, IGicService service, CancellationToken cancellationToken) =>
                service.UpdateAsync(id, gic, cancellationToken))
            .WithName("UpdateGic")
            .WithSummary("Replaces the terms of a GIC.");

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
