using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>Tags: labels for transactions across categories, any number per transaction.</summary>
public static class TagEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var tags = finance.MapGroup("/Tags");

        tags.MapGet("", async (ITagService service, CancellationToken cancellationToken) =>
                (await service.GetAllAsync(cancellationToken)).Select(ToOutput).ToList())
            .WithName("ListTags")
            .WithSummary("All tags, by name, with how many transactions have each.");

        tags.MapPost("", async Task<Created<TagOutputDto>> (TagInputDto tag, ITagService service, CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, ToOutput(await service.AddAsync(tag.Name, cancellationToken))))
            .WithName("AddTag")
            .WithSummary("Adds a tag. A name that exists (ignoring case) gets 409.");

        tags.MapPut("/{id:guid}", async (Guid id, TagInputDto tag, ITagService service, CancellationToken cancellationToken) =>
                ToOutput(await service.RenameAsync(id, tag.Name, cancellationToken)))
            .WithName("RenameTag")
            .WithSummary("Renames it; every transaction with it follows.");

        tags.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, ITagService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteTag")
            .WithSummary("Deletes it; its transactions just lose it.");
    }

    private static TagOutputDto ToOutput(TagSummary summary) =>
        new() { Id = summary.Tag.Id, Name = summary.Tag.Name, TransactionCount = summary.TransactionCount };
}
