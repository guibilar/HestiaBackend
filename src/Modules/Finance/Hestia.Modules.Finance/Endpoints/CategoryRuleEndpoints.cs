using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Platform.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// The rules that categorise imported transactions: the first rule (by position) whose keyword the description
/// contains decides. Changing them affects later imports; <c>POST /api/Transaction/ApplyRules</c> re-applies
/// them to stored transactions.
/// </summary>
public static class CategoryRuleEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var rules = finance.MapGroup("/CategoryRules");

        rules.MapGet("", async (ICategoryRuleService service, CancellationToken cancellationToken) =>
                (await service.GetAllAsync(cancellationToken)).Select(CategoryRuleMapping.ToOutput).ToList())
            .WithName("ListCategoryRules")
            .WithSummary("All category rules, in the order they are checked.")
            .WithDescription(
                "The first rule (by position) whose keyword the description contains decides the category. A change " +
                "affects later imports; POST /api/Transaction/ApplyRules applies it to stored transactions.");

        rules.MapPost("", async Task<Created<CategoryRuleOutputDto>> (CategoryRuleInputDto rule, ICategoryRuleService service,
                CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null,
                    (await service.AddAsync(rule.Keyword, rule.CategoryId!.Value, rule.Position, cancellationToken)).ToOutput()))
            .WithName("AddCategoryRule")
            .WithSummary("Adds a category rule, at a position or at the end. A keyword that exists gets 409.");

        rules.MapPut("/{id:guid}", async (Guid id, CategoryRuleUpdateDto rule, ICategoryRuleService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, rule.Keyword, rule.CategoryId!.Value, cancellationToken)).ToOutput())
            .WithName("UpdateCategoryRule")
            .WithSummary("Changes the keyword and the category of a rule.");

        rules.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, ICategoryRuleService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteCategoryRule")
            .WithSummary("Deletes a category rule.");

        rules.MapPost("/{id:guid}/Move", async (Guid id, CategoryRuleMoveDto move, ICategoryRuleService service, CancellationToken cancellationToken) =>
                (await service.MoveAsync(id, move.Position!.Value, cancellationToken)).Select(CategoryRuleMapping.ToOutput).ToList())
            .WithName("MoveCategoryRule")
            .WithSummary("Moves a rule to another position; returns all rules in their new order.");

        rules.MapPost("/Preview", async (CategoryRulePreviewInputDto rule, ICategoryRuleService service, CancellationToken cancellationToken) =>
                (await service.PreviewAsync(rule.Keyword, rule.CategoryId!.Value, rule.ExcludeTransactionId, cancellationToken)).ToOutput())
            .ReadOnlyQuery()
            .WithName("PreviewCategoryRule")
            .WithSummary("How many stored transactions would change category if this rule were added first and the rules re-applied.");
    }
}
