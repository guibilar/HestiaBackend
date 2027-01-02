using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Finance.Endpoints;

/// <summary>Savings goals with their GIC plans, and the rates, the tax profile and the limits that the plans use.</summary>
public static class GoalEndpoints
{
    public static void Map(IEndpointRouteBuilder finance)
    {
        var goals = finance.MapGroup("/Goals");

        goals.MapGet("", (IGoalService service, CancellationToken cancellationToken) => service.GetAllAsync(cancellationToken))
            .WithName("ListGoals")
            .WithSummary("All savings goals by purchase date, archived ones included, with the totals of their plans and the values that are missing.");

        goals.MapPost("", async Task<Created<GoalOutputDto>> (GoalInputDto goal, IGoalService service, CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, await service.AddAsync(goal, cancellationToken)))
            .WithName("AddGoal")
            .WithSummary("Adds a savings goal.");

        goals.MapPut("/{id:guid}", (Guid id, GoalInputDto goal, IGoalService service, CancellationToken cancellationToken) =>
                service.UpdateAsync(id, goal, cancellationToken))
            .WithName("UpdateGoal")
            .WithSummary("Changes a savings goal, or archives it (`archived`).");

        goals.MapGet("/{id:guid}/plan", (Guid id, IGoalService service, CancellationToken cancellationToken) =>
                service.GetPlanAsync(id, cancellationToken))
            .WithName("GetGoalPlan")
            .WithSummary("The GIC plan of the goal today: the next purchase, each GIC, the totals, and the gap.")
            .WithDescription("Nothing is stored. A value that is missing is in `goal.missing`; with `stopsThePlan`, there are no totals.");

        goals.MapGet("/{id:guid}/versions", (Guid id, IGoalService service, CancellationToken cancellationToken) =>
                service.GetVersionsAsync(id, cancellationToken))
            .WithName("ListGoalPlanVersions")
            .WithSummary("The kept versions of the plan, newest first: one for each change that gave another plan.");

        goals.MapGet("/{id:guid}/versions/{versionId:guid}", (Guid id, Guid versionId, IGoalService service, CancellationToken cancellationToken) =>
                service.GetVersionAsync(id, versionId, cancellationToken))
            .WithName("GetGoalPlanVersion")
            .WithSummary("One kept version, with its inputs, rates and steps.");

        goals.MapPost("/{id:guid}/gics", async Task<Created<GicOutputDto>> (Guid id, GicInputDto gic, IGicService service,
                CancellationToken cancellationToken) =>
                TypedResults.Created((string?)null, await service.AddAsync(gic, id, cancellationToken)))
            .WithName("AddGoalGic")
            .WithSummary("Records a GIC that was bought for the goal. The plan then uses it in place of the deposit.")
            .WithDescription("400 on `maturityDate` when the GIC matures after the purchase date.");

        finance.MapPut("/Gics/{id:guid}/goal", (Guid id, GicGoalInputDto goal, IGicService service, CancellationToken cancellationToken) =>
                service.SetGoalAsync(id, goal.GoalId, cancellationToken))
            .WithName("SetGicGoal")
            .WithSummary("Counts a GIC for a savings goal, or takes it off (null).");

        var rates = finance.MapGroup("/SavingsRates");

        rates.MapGet("", (IGoalService service, CancellationToken cancellationToken) => service.GetRatesAsync(cancellationToken))
            .WithName("ListSavingsRates")
            .WithSummary("The newest GIC and notice account rates of each bank. `stale`: more than 7 days old.");

        rates.MapPut("", (SavingsRatesInputDto input, IGoalService service, CancellationToken cancellationToken) =>
                service.SaveRatesAsync(input, cancellationToken))
            .WithName("SaveSavingsRates")
            .WithSummary("Enters the rates of a bank on a day.");

        rates.MapDelete("/{id:guid}", async Task<NoContent> (Guid id, IGoalService service, CancellationToken cancellationToken) =>
            {
                await service.RemoveRateAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DeleteSavingsRate")
            .WithSummary("Deletes a rate. The rate that the bank had before counts again.");

        finance.MapGet("/SavingsProfile", (IGoalService service, CancellationToken cancellationToken) => service.GetProfileAsync(cancellationToken))
            .WithName("GetSavingsProfile")
            .WithSummary("The marginal tax rate and the earlier FHSA deposits.");

        finance.MapPut("/SavingsProfile", (SavingsProfileInputDto input, IGoalService service, CancellationToken cancellationToken) =>
                service.SaveProfileAsync(input, cancellationToken))
            .WithName("SaveSavingsProfile")
            .WithSummary("Replaces the marginal tax rate and the earlier FHSA deposits.");

        finance.MapGet("/SavingsLimits", (IGoalService service, CancellationToken cancellationToken) => service.GetLimitsAsync(cancellationToken))
            .WithName("ListSavingsLimits")
            .WithSummary("The FHSA, TFSA and deposit insurance limits by year. `assumed`: not entered, so the ones of the last known year.");

        finance.MapPut("/SavingsLimits/{year:int}", (int year, SavingsLimitsInputDto input, IGoalService service, CancellationToken cancellationToken) =>
                service.SaveLimitsAsync(year, input, cancellationToken))
            .WithName("SaveSavingsLimits")
            .WithSummary("Enters the limits of a year.");
    }
}
