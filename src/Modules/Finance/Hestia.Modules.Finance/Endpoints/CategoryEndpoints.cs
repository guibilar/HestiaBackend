using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The categories transactions, category rules and budgets use.</summary>
public static class CategoryEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var categories = finance.MapGroup("/Categories");

        categories.MapGet("", async (ICategoryService service, CancellationToken cancellationToken) =>
                (await service.GetAllAsync(cancellationToken)).Select(CategoryMapping.ToOutput).ToList())
            .WithName("ListCategories")
            .WithSummary("All categories, by name, with how many transactions and rules use each.");

        categories.MapPost("", async Task<Created<CategoryOutputDto>> (CategoryInputDto category, ICategoryService service,
                CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, (await service.AddAsync(category.Name, category.Color, cancellationToken)).ToOutput()))
            .WithName("AddCategory")
            .WithSummary("Adds a category. A name that exists gets 409.");

        categories.MapPut("/{id:guid}", async (Guid id, CategoryInputDto category, ICategoryService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, category.Name, category.Color, cancellationToken)).ToOutput())
            .WithName("UpdateCategory")
            .WithSummary("Renames and/or recolours the category; everything using it follows.");

        categories.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, Guid? moveTo, ICategoryService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, moveTo, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteCategory")
            .WithSummary("Deletes the category after moving its transactions and rules to another one.")
            .WithDescription(
                "The transactions (deleted ones included) and the rules move to moveTo, or to Other when it is omitted. " +
                "Budgets that counted the category stop counting it. The built-in categories (Other, Rent) give 409.");
    }
}
