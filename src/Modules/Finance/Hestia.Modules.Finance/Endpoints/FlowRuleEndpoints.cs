using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>
/// The rules that decide whether a transaction is spending, a refund, income, a transfer or ignored: the rule with the
/// longest keyword the description contains wins, and without one money out is spending and money in depends on the
/// account. Changing them affects later imports; <c>POST /api/Transaction/ApplyRules</c> re-applies them.
/// </summary>
public static class FlowRuleEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var rules = finance.MapGroup("/FlowRules");

        rules.MapGet("", async (IFlowRuleService service, CancellationToken cancellationToken) =>
                (await service.GetAllAsync(cancellationToken)).Select(FlowRuleMapping.ToOutput).ToList())
            .WithName("ListFlowRules")
            .WithSummary("All flow rules, by keyword.")
            .WithDescription(
                "The rule with the longest keyword that the description contains decides the flow (spending, refund, " +
                "income, transfer, ignored). A change affects later imports; POST /api/Transaction/ApplyRules applies it to stored transactions.");

        rules.MapPost("", async Task<Created<FlowRuleOutputDto>> (FlowRuleInputDto rule, IFlowRuleService service, CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, (await service.AddAsync(rule.Keyword, rule.Flow!.Value, cancellationToken)).ToOutput()))
            .WithName("AddFlowRule")
            .WithSummary("Adds a flow rule. A keyword that exists gets 409.");

        rules.MapPut("/{id:guid}", async (Guid id, FlowRuleInputDto rule, IFlowRuleService service, CancellationToken cancellationToken) =>
                (await service.UpdateAsync(id, rule.Keyword, rule.Flow!.Value, cancellationToken)).ToOutput())
            .WithName("UpdateFlowRule")
            .WithSummary("Changes the keyword and the flow of a rule.");

        rules.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IFlowRuleService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteFlowRule")
            .WithSummary("Deletes a flow rule.");
    }
}
