using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>The budgets: an amount for a period, for some categories or for linked transactions.</summary>
public static class BudgetEndpoints
{
    public const string Prefix = "/api/Budget";

    public static void Map(IEndpointRouteBuilder finance)
    {
        var budgets = finance.MapGroup("/Budget");

        budgets.MapPost("", async Task<Created<BudgetOutputDto>> (BudgetInputDto budget, IBudgetService service, CancellationToken cancellationToken) =>
            {
                var result = await service.AddAsync(budget.ToModel(), cancellationToken);
                return TypedResults.Created($"{Prefix}/{result.Budget.Id}", result.ToOutput());
            })
            .WithName("AddBudget")
            .WithSummary("Adds a budget.");

        budgets.MapPut("/{id:guid}", async (Guid id, BudgetInputDto budget, IBudgetService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(budget.ToModel(id), cancellationToken)).ToOutput())
            .WithName("UpdateBudget")
            .WithSummary("Changes a budget (all its details).");

        budgets.MapGet("/{id:guid}", async (Guid id, IBudgetService service, CancellationToken cancellationToken) =>
                (await service.GetByIdAsync(id, cancellationToken)).ToOutput())
            .WithName("GetBudget")
            .WithSummary("One budget, with what was spent against it.");

        budgets.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IBudgetService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteBudget")
            .WithSummary("Deletes a budget.");

        budgets.MapPost("/Filter", async (BudgetFilterDto? filter, IBudgetService service, CancellationToken cancellationToken) =>
                (await service.FilterAsync(filter ?? new BudgetFilterDto(), cancellationToken)).Map(BudgetMapping.ToOutput))
            .ReadOnlyQuery()
            .WithName("FilterBudgets")
            .WithSummary("A page of budgets that match the criteria (all optional). The body can be empty.");
    }
}
