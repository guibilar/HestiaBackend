using System.Text.Json;
using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Goals;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Services;

public class GoalService(IGoalRepository goals, IGicRepository gics, GoalPlans plans, IUnitOfWork unitOfWork) : IGoalService
{
    public async Task<List<GoalOutputDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var inputs = await plans.LoadAsync(cancellationToken);
        return (await goals.GetAllAsync(cancellationToken))
            .Select(goal => goal.Archived ? GoalPlanner.ToOutput(goal) : GoalPlans.Plan(inputs, goal, details: false).Goal)
            .ToList();
    }

    public Task<GoalOutputDto> AddAsync(GoalInputDto input, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            var goal = new SavingsGoal { Id = Guid.CreateVersion7(), Name = "", Issuer = "" };
            Apply(goal, input);
            await goals.AddAsync(goal, ct);
            return await KeptAsync(goal, ct);
        }, cancellationToken);

    public Task<GoalOutputDto> UpdateAsync(Guid id, GoalInputDto input, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            var goal = await GoalAsync(id, ct);
            Apply(goal, input);
            foreach (var gic in (await gics.GetAllAsync(ct)).Where(gic => gic.GoalId == id))
            {
                var ends = GicTerms.Of(gic).MaturityDate;
                if (ends > goal.PurchaseDate)
                {
                    throw new InvalidInputException("purchaseDate",
                        $"The {gic.Issuer} GIC of this goal matures on {ends:yyyy-MM-dd}. Choose that day or later, or take the GIC off the goal.");
                }
                if (gic.Account!.Plan == RegisteredPlan.Fhsa && !goal.FirstHome)
                {
                    throw new InvalidInputException("firstHome", "This goal has a GIC in an FHSA, and an FHSA is for a first home only.");
                }
            }
            await goals.SaveChangesAsync(ct);
            return await KeptAsync(goal, ct);
        }, cancellationToken);

    public async Task<GoalPlan> GetPlanAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var goal = await GoalAsync(id, cancellationToken);
        return GoalPlans.Plan(await plans.LoadAsync(cancellationToken), goal);
    }

    public async Task<List<GoalPlanVersionDto>> GetVersionsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await GoalAsync(id, cancellationToken);
        return (await goals.GetVersionsAsync(id, cancellationToken)).Select(version =>
        {
            var plan = Read(version);
            return new GoalPlanVersionDto
            {
                Id = version.Id,
                CreatedAt = version.CreatedAt,
                CalculationId = version.CalculationId,
                TargetAmount = plan.Goal.TargetAmount,
                PurchaseDate = plan.Goal.PurchaseDate,
                MonthlyDeposit = plan.Goal.MonthlyDeposit,
                TotalDeposited = plan.TotalDeposited,
                TotalBeforeTax = plan.Goal.TotalBeforeTax,
                TotalAfterTax = plan.Goal.TotalAfterTax,
                Gap = plan.Goal.Gap
            };
        }).ToList();
    }

    public async Task<GoalPlan> GetVersionAsync(Guid id, Guid versionId, CancellationToken cancellationToken = default) =>
        Read((await goals.GetVersionsAsync(id, cancellationToken)).SingleOrDefault(version => version.Id == versionId)
             ?? throw new NotFoundException(nameof(GoalPlanVersion), versionId));

    public async Task<List<SavingsRateOutputDto>> GetRatesAsync(CancellationToken cancellationToken = default) =>
        (await goals.GetRatesAsync(cancellationToken))
        .GroupBy(rate => (rate.IssuerKey, rate.TermMonths))
        .Select(group => group.MaxBy(rate => rate.EffectiveDate)!)
        .OrderBy(rate => rate.IssuerKey, StringComparer.Ordinal).ThenBy(rate => rate.TermMonths)
        .Select(rate => GoalPlanner.ToOutput(rate, plans.Today))
        .ToList();

    public Task<List<SavingsRateOutputDto>> SaveRatesAsync(SavingsRatesInputDto input, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            var day = input.EffectiveDate ?? plans.Today;
            if (day > plans.Today)
            {
                throw new InvalidInputException("effectiveDate", "The date of the rates must not be after today.");
            }
            var key = GoalPlanner.IssuerKey(input.Issuer);
            if (key.Length == 0)
            {
                throw new InvalidInputException("issuer", "Enter the name of the bank.");
            }
            var stored = (await goals.GetRatesAsync(ct)).Where(rate => rate.IssuerKey == key && rate.EffectiveDate == day)
                .ToDictionary(rate => rate.TermMonths);
            foreach (var entered in input.Rates)
            {
                if (!stored.TryGetValue(entered.TermMonths!.Value, out var rate))
                {
                    rate = new SavingsRate
                    {
                        Id = Guid.CreateVersion7(), Issuer = "", IssuerKey = key, TermMonths = entered.TermMonths.Value, EffectiveDate = day
                    };
                    goals.AddRate(rate);
                }
                rate.Issuer = GoalPlanner.Spaced(input.Issuer);
                rate.Rate = entered.Rate!.Value;
                rate.Source = string.IsNullOrWhiteSpace(input.Source) ? null : input.Source.Trim();
            }
            await goals.SaveChangesAsync(ct);
            await plans.KeepVersionsAsync(ct);
            return await GetRatesAsync(ct);
        }, cancellationToken);

    public Task RemoveRateAsync(Guid id, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            var rate = (await goals.GetRatesAsync(ct)).SingleOrDefault(r => r.Id == id) ?? throw new NotFoundException(nameof(SavingsRate), id);
            goals.RemoveRate(rate);
            await goals.SaveChangesAsync(ct);
            await plans.KeepVersionsAsync(ct);
            return true;
        }, cancellationToken);

    public async Task<SavingsProfileDto> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        var profile = await goals.GetProfileAsync(cancellationToken);
        var year = plans.Today.Year;
        return new SavingsProfileDto
        {
            MarginalTaxRate = profile?.MarginalTaxRate,
            // The deposits of an earlier year need a new answer: the deposits of that year came after them.
            FhsaDeposits = profile?.FhsaDepositsYear == year ? profile.FhsaDeposits : null,
            Year = year
        };
    }

    public Task<SavingsProfileDto> SaveProfileAsync(SavingsProfileInputDto input, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            var profile = await goals.GetProfileAsync(ct);
            if (profile is null)
            {
                profile = new SavingsProfile { Id = SavingsProfile.TheId };
                goals.AddProfile(profile);
            }
            profile.MarginalTaxRate = input.MarginalTaxRate;
            profile.FhsaDeposits = input.FhsaDeposits;
            profile.FhsaDepositsYear = input.FhsaDeposits is null ? null : plans.Today.Year;
            await goals.SaveChangesAsync(ct);
            await plans.KeepVersionsAsync(ct);
            return await GetProfileAsync(ct);
        }, cancellationToken);

    public async Task<List<SavingsLimitsDto>> GetLimitsAsync(CancellationToken cancellationToken = default)
    {
        var limits = await goals.GetLimitsAsync(cancellationToken);
        var year = plans.Today.Year;
        return limits.Select(l => l.Year).Union([year, year + 1]).Order().Select(y => LimitsOf(limits, y)).ToList();
    }

    public Task<SavingsLimitsDto> SaveLimitsAsync(int year, SavingsLimitsInputDto input, CancellationToken cancellationToken = default) =>
        unitOfWork.InTransactionAsync(async ct =>
        {
            if (year < 2023 || year > plans.Today.Year + GoalLimits.MaxYears)
            {
                throw new InvalidInputException("year", $"Choose a year from 2023 to {plans.Today.Year + GoalLimits.MaxYears}.");
            }
            var limits = await goals.GetLimitsAsync(ct);
            var row = limits.SingleOrDefault(l => l.Year == year);
            if (row is null)
            {
                row = new SavingsLimits { Year = year };
                limits.Add(row);
                goals.AddLimits(row);
            }
            (row.Fhsa, row.Tfsa, row.DepositInsurance) = (input.Fhsa!.Value, input.Tfsa!.Value, input.DepositInsurance!.Value);
            await goals.SaveChangesAsync(ct);
            await plans.KeepVersionsAsync(ct);
            return LimitsOf(limits, year);
        }, cancellationToken);

    private static SavingsLimitsDto LimitsOf(List<SavingsLimits> all, int year)
    {
        var (limits, assumed) = GoalPlanner.LimitsOf(all, year);
        return new SavingsLimitsDto { Year = year, Fhsa = limits.Fhsa, Tfsa = limits.Tfsa, DepositInsurance = limits.DepositInsurance, Assumed = assumed };
    }

    private async Task<SavingsGoal> GoalAsync(Guid id, CancellationToken cancellationToken) =>
        await goals.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(SavingsGoal), id);

    private async Task<GoalOutputDto> KeptAsync(SavingsGoal goal, CancellationToken cancellationToken)
    {
        await plans.KeepVersionsAsync(cancellationToken);
        return goal.Archived
            ? GoalPlanner.ToOutput(goal)
            : GoalPlans.Plan(await plans.LoadAsync(cancellationToken), goal, details: false).Goal;
    }

    private static GoalPlan Read(GoalPlanVersion version) => JsonSerializer.Deserialize<GoalPlan>(version.Plan, GoalPlans.Json)!;

    private static void Apply(SavingsGoal goal, GoalInputDto input)
    {
        goal.Name = input.Name.Trim();
        goal.TargetAmount = input.TargetAmount!.Value;
        goal.PurchaseDate = input.PurchaseDate!.Value;
        goal.MonthlyDeposit = input.MonthlyDeposit!.Value;
        goal.FirstDepositDate = input.FirstDepositDate!.Value;
        goal.StartAmount = input.StartAmount ?? 0m;
        goal.Issuer = GoalPlanner.Spaced(input.Issuer);
        goal.BufferDays = input.BufferDays ?? GoalLimits.DefaultBufferDays;
        goal.FirstHome = input.FirstHome;
        goal.Archived = input.Archived;
        if (goal.Name.Length == 0)
        {
            throw new InvalidInputException("name", "Enter a name.");
        }
        if (goal.Issuer.Length == 0)
        {
            throw new InvalidInputException("issuer", "Enter the name of the bank.");
        }
    }
}
