using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Models;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Goals;

/// <summary>Reads what the plans need, and keeps the versions of the plans.</summary>
public class GoalPlans(IGoalRepository goals, IGicRepository gics, IAccountRepository accounts, ReportingCalendar calendar, TimeProvider time)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public DateOnly Today => DateOnly.FromDateTime(calendar.Today());

    public static GoalPlan Plan(PlannerInputs inputs, SavingsGoal goal, bool details = true)
    {
        var plan = GoalPlanner.Plan(inputs, goal, details);
        if (details && !plan.Goal.Missing.Any(value => value.StopsThePlan))
        {
            plan.CalculationId = CalculationId(plan);
        }
        return plan;
    }

    /// <summary>
    /// Keeps the plan of each goal that is not archived, when it is not the same as its last version. Call it after a
    /// change that is saved, in the same transaction.
    /// </summary>
    public async Task KeepVersionsAsync(CancellationToken cancellationToken)
    {
        var inputs = await LoadAsync(cancellationToken);
        foreach (var goal in inputs.Goals)
        {
            var plan = Plan(inputs, goal);
            if (plan.CalculationId is { } id && id != await goals.GetLastCalculationIdAsync(goal.Id, cancellationToken))
            {
                goals.AddVersion(new GoalPlanVersion
                {
                    Id = Guid.CreateVersion7(),
                    GoalId = goal.Id,
                    CreatedAt = time.GetUtcNow(),
                    CalculationId = id,
                    Plan = JsonSerializer.Serialize(plan, Json)
                });
            }
        }
        await goals.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Refuses a GIC that does not fit its goal.</summary>
    public static void CheckFits(SavingsGoal goal, DateOnly maturityDate, Account account)
    {
        if (maturityDate > goal.PurchaseDate)
        {
            throw new InvalidInputException("maturityDate",
                $"This GIC matures on {maturityDate:yyyy-MM-dd}, after the purchase date of \"{goal.Name}\" ({goal.PurchaseDate:yyyy-MM-dd}).");
        }
        if (account.Plan == RegisteredPlan.Rrsp)
        {
            throw new InvalidInputException("accountId", "A savings goal does not use an RRSP.");
        }
        if (account.Plan == RegisteredPlan.Fhsa && !goal.FirstHome)
        {
            throw new InvalidInputException("accountId", $"An FHSA is for a first home only, and \"{goal.Name}\" is not one.");
        }
    }

    public async Task<PlannerInputs> LoadAsync(CancellationToken cancellationToken)
    {
        var today = Today;
        var all = await gics.GetAllAsync(cancellationToken);
        var summaries = await accounts.GetSummariesAsync(today.Year, cancellationToken);
        var profile = await goals.GetProfileAsync(cancellationToken);
        var held = all.Where(gic => gic.GoalId is not null).Select(gic => (gic.GoalId, Gic: Held(gic, all))).ToList();
        var rates = (await goals.GetRatesAsync(cancellationToken))
            .GroupBy(rate => (rate.IssuerKey, rate.TermMonths))
            .ToDictionary(group => group.Key, group => group.MaxBy(rate => rate.EffectiveDate)!);

        PlanAccount? Account(RegisteredPlan plan)
        {
            var ofPlan = summaries.Where(a => a.Account.Plan == plan && a.Account.Type.HoldsSavings()).ToList();
            if (ofPlan.Count == 0)
            {
                return null;
            }
            var first = ofPlan[0].Account;
            if (plan == RegisteredPlan.None)
            {
                return new PlanAccount(first.Id, first.Name, null);
            }
            var used = UsedThisYear(ofPlan, held.Select(h => h.Gic), plan, today.Year);
            // The room is the one of the person: the same figure in two accounts counts once.
            var entered = ofPlan.Where(a => a.Account.ContributionRoomYear == today.Year).Max(a => a.Account.ContributionRoom);
            decimal? lifetime = plan != RegisteredPlan.Fhsa ? decimal.MaxValue
                : profile?.FhsaDepositsYear == today.Year && profile.FhsaDeposits is { } before ? GoalPlanner.FhsaLifetimeLimit - before - used
                : null;
            return new PlanAccount(first.Id, first.Name, entered is { } room ? Math.Max(0m, room - used) : null, lifetime);
        }

        var open = (await goals.GetAllAsync(cancellationToken)).Where(goal => !goal.Archived).ToList();
        return new PlannerInputs(
            today,
            open,
            held.ToLookup(h => h.GoalId!.Value, h => h.Gic),
            rates,
            Account(RegisteredPlan.Fhsa),
            Account(RegisteredPlan.Tfsa),
            Account(RegisteredPlan.None),
            profile?.MarginalTaxRate,
            await goals.GetLimitsAsync(cancellationToken),
            all.Where(gic => open.All(goal => goal.Id != gic.GoalId) && gic.Kind != GicKind.Bond && GicTerms.Of(gic).MaturityDate > today)
                .Select(gic => new OtherDeposit(GoalPlanner.IssuerKey(gic.Issuer), gic.Account!.Plan, GicCalculator.Payments(GicTerms.Of(gic))[^1].Amount, gic.GoalId))
                .ToList());
    }

    /// <summary>
    /// What went into a plan this year: the transfers of its accounts, or the GICs of the goals when their statements are
    /// not imported yet. The larger one, so the same money does not count two times.
    /// </summary>
    private static decimal UsedThisYear(List<AccountSummary> accounts, IEnumerable<HeldGic> held, RegisteredPlan plan, int year) =>
        Math.Max(accounts.Sum(a => a.Deposited),
            held.Where(g => g.Plan == plan && g.Terms.StartDate.Year == year).Sum(g => g.Contribution));

    private static HeldGic Held(Gic gic, List<Gic> all)
    {
        var terms = GicTerms.Of(gic);
        var renewed = gic.RenewedFromId is { } id ? all.SingleOrDefault(g => g.Id == id) : null;
        var renewal = all.SingleOrDefault(g => g.RenewedFromId == gic.Id);
        var fromRenewed = renewed is null ? 0m : Math.Min(gic.Principal, GicCalculator.Payments(GicTerms.Of(renewed))[^1].Amount);
        return new HeldGic(gic.Id, terms, gic.Account!.Plan, gic.AccountId, gic.Account.Name, gic.Issuer, gic.Kind,
            gic.Principal - (renewed?.GoalId == gic.GoalId ? fromRenewed : 0m),
            gic.Principal - (renewed?.Account!.Plan == gic.Account.Plan ? fromRenewed : 0m),
            renewal is not null && renewal.GoalId == gic.GoalId
                ? Math.Min(renewal.Principal, GicCalculator.Payments(terms)[^1].Amount)
                : 0m);
    }

    /// <summary>A short hash of the inputs and the results. The day and the messages are not in it.</summary>
    private static string CalculationId(GoalPlan plan)
    {
        var text = JsonSerializer.Serialize(new
        {
            plan.Goal, plan.Steps, plan.TotalInterest, plan.Tax, plan.ExtraMonthlyDeposit, plan.LaterPurchaseDate,
            Rates = plan.Rates.Select(rate => new { rate.TermMonths, rate.Rate, rate.EffectiveDate })
        }, Json);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }
}
