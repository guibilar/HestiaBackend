using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Events;
using Hestia.Modules.Finance.Application.Goals;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Domain.Exceptions;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Services;

public class GicService(
    IGicRepository gics,
    IAccountRepository accounts,
    IPriceIndexRepository prices,
    ReportingCalendar calendar,
    FinanceChanges changes,
    GicCash cash,
    IGoalRepository goals,
    GoalPlans plans) : IGicService
{
    public async Task<List<GicOutputDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var today = Today();
        return Outputs(await gics.GetAllAsync(cancellationToken), today);
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        await gics.GetByIdAsync(id, cancellationToken) is not null;

    // Each change runs in FinanceChanges with the sync of the cash rows (GicCash): the GIC and its transactions commit
    // together, with their events.

    public Task<GicOutputDto> AddAsync(GicInputDto input, Guid? goalId = null, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Spending, async ct =>
        {
            var account = await HoldingAccountAsync(input.AccountId!.Value, ct);
            var cashAccount = await CashAccountAsync(input, ct);
            await CheckGoalAsync(goalId, input.MaturityDate!.Value, account, ct);
            var gic = new Gic { Id = Guid.CreateVersion7(), Issuer = input.Issuer.Trim(), GoalId = goalId };
            Apply(gic, input);
            await gics.AddAsync(gic, ct);
            await cash.SyncAsync(cancellationToken: ct);
            await KeepPlansAsync(goalId, ct);
            return ToOutput(gic, account, cashAccount, Today(), renewedToId: null);
        }, cancellationToken);

    public async Task<GicOutputDto> RenewAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default)
    {
        try
        {
            return await changes.RunAsync(ChangeEffect.Spending, async ct =>
            {
                var renewed = await gics.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(Gic), id);
                if (await gics.GetRenewalOfAsync(id, ct) is not null)
                {
                    throw new ConflictException(AlreadyRenewed);
                }
                var account = await HoldingAccountAsync(input.AccountId!.Value, ct);
                var cashAccount = await CashAccountAsync(input, ct);
                CheckRenewalStart(input.StartDate!.Value, renewed);
                // The money stays in the goal.
                await CheckGoalAsync(renewed.GoalId, input.MaturityDate!.Value, account, ct);
                var gic = new Gic
                {
                    Id = Guid.CreateVersion7(), Issuer = input.Issuer.Trim(), RenewedFromId = renewed.Id, GoalId = renewed.GoalId
                };
                Apply(gic, input);
                await gics.AddAsync(gic, ct);
                await cash.SyncAsync(cancellationToken: ct);
                await KeepPlansAsync(gic.GoalId, ct);
                return ToOutput(gic, account, cashAccount, Today(), renewedToId: null);
            }, cancellationToken);
        }
        catch (DuplicateEntityException)
        {
            // A request at the same time renewed the GIC first (the unique index on the renewed GIC).
            throw new ConflictException(AlreadyRenewed);
        }
    }

    public Task<GicOutputDto> UpdateAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Spending, ct => UpdateOnceAsync(id, input, ct), cancellationToken);

    private async Task<GicOutputDto> UpdateOnceAsync(Guid id, GicInputDto input, CancellationToken cancellationToken)
    {
        var gic = await gics.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Gic), id);
        var account = await HoldingAccountAsync(input.AccountId!.Value, cancellationToken);
        var cashAccount = await CashAccountAsync(input, cancellationToken);
        var renewal = await gics.GetRenewalOfAsync(id, cancellationToken);
        // A cashed GIC ends on the day it was cashed (checked below to stay inside the term).
        if (renewal is not null && gic.CashedOn is null && input.MaturityDate!.Value > renewal.StartDate)
        {
            throw new InvalidInputException("maturityDate",
                $"The renewal of this GIC starts on {renewal.StartDate:yyyy-MM-dd}. The maturity date must not be after that day.");
        }
        if (gic.RenewedFromId is { } renewedId && await gics.GetByIdAsync(renewedId, cancellationToken) is { } renewed)
        {
            CheckRenewalStart(input.StartDate!.Value, renewed);
        }
        if (gic.CashedOn is { } cashed)
        {
            // The day it was cashed stays inside the term, and the GIC stays cashable.
            if (!input.Cashable)
            {
                throw new InvalidInputException("cashable", $"This GIC was cashed on {cashed:yyyy-MM-dd}. Undo the cash out first.");
            }
            if (input.StartDate!.Value >= cashed || input.MaturityDate!.Value <= cashed)
            {
                throw new InvalidInputException("maturityDate",
                    $"This GIC was cashed on {cashed:yyyy-MM-dd}: that day must be after the start and before the maturity. Undo the cash out first.");
            }
        }
        await CheckGoalAsync(gic.GoalId, gic.CashedOn ?? input.MaturityDate!.Value, account, cancellationToken);
        Apply(gic, input);
        await gics.SaveChangesAsync(cancellationToken);
        await cash.SyncAsync(cancellationToken: cancellationToken);
        await KeepPlansAsync(gic.GoalId, cancellationToken);
        return ToOutput(gic, account, cashAccount, Today(), renewal?.Id);
    }

    public Task RemoveAsync(Guid id, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Spending, async ct =>
        {
            var gic = await gics.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(Gic), id);
            // Its rows go away and the statement rows that they matched come back.
            await cash.SyncAsync(without: id, cancellationToken: ct);
            // The renewal stays, as a GIC bought with new money: its rows then have the purchase.
            var renewal = await gics.GetRenewalOfAsync(id, ct);
            if (renewal is not null)
            {
                renewal.RenewedFromId = null;
            }
            await gics.RemoveAsync(gic, ct);
            if (renewal is not null)
            {
                await cash.SyncAsync(cancellationToken: ct);
            }
            await KeepPlansAsync(gic.GoalId, ct);
        }, cancellationToken);

    public Task<GicOutputDto> CashOutAsync(Guid id, GicCashOutInputDto input, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Spending, async ct =>
        {
            var gic = await gics.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(Gic), id);
            var day = input.Date ?? Today();
            if (!gic.Cashable)
            {
                throw new ConflictException("This GIC is not cashable: it pays out at maturity only.");
            }
            if (gic.CashedOn is not null)
            {
                throw new ConflictException($"This GIC was cashed on {gic.CashedOn:yyyy-MM-dd} already.");
            }
            if (day <= gic.StartDate || day >= gic.MaturityDate)
            {
                throw new InvalidInputException("date",
                    $"A GIC is cashed after its start ({gic.StartDate:yyyy-MM-dd}) and before its maturity ({gic.MaturityDate:yyyy-MM-dd}).");
            }
            if (day > Today())
            {
                throw new InvalidInputException("date", "The day of the cash out must not be after today.");
            }
            // A renewal holds the money from the maturity date: cash out first, then renew.
            if (await gics.GetRenewalOfAsync(id, ct) is not null)
            {
                throw new ConflictException("This GIC has a renewal. Delete the renewal first to cash out the GIC.");
            }
            gic.CashedOn = day;
            await gics.SaveChangesAsync(ct);
            await cash.SyncAsync(cancellationToken: ct);
            await KeepPlansAsync(gic.GoalId, ct);
            return await OutputAsync(gic, ct);
        }, cancellationToken);

    public Task<GicOutputDto> UndoCashOutAsync(Guid id, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Spending, async ct =>
        {
            var gic = await gics.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(Gic), id);
            if (gic.CashedOn is null)
            {
                return await OutputAsync(gic, ct);
            }
            if (await gics.GetRenewalOfAsync(id, ct) is { } renewal && renewal.StartDate < gic.MaturityDate)
            {
                throw new ConflictException(
                    $"The renewal of this GIC starts on {renewal.StartDate:yyyy-MM-dd}, before its maturity. Change or delete the renewal first.");
            }
            await CheckGoalAsync(gic.GoalId, gic.MaturityDate, (await accounts.GetByIdAsync(gic.AccountId, ct))!, ct);
            gic.CashedOn = null;
            await gics.SaveChangesAsync(ct);
            await cash.SyncAsync(cancellationToken: ct);
            await KeepPlansAsync(gic.GoalId, ct);
            return await OutputAsync(gic, ct);
        }, cancellationToken);

    public Task<GicOutputDto> SetGoalAsync(Guid id, Guid? goalId, CancellationToken cancellationToken = default) =>
        changes.RunAsync(ChangeEffect.Other, async ct =>
        {
            var gic = await gics.GetByIdAsync(id, ct) ?? throw new NotFoundException(nameof(Gic), id);
            await CheckGoalAsync(goalId, Terms(gic).MaturityDate, (await accounts.GetByIdAsync(gic.AccountId, ct))!, ct);
            var before = gic.GoalId;
            gic.GoalId = goalId;
            await gics.SaveChangesAsync(ct);
            await KeepPlansAsync(goalId ?? before, ct);
            return await OutputAsync(gic, ct);
        }, cancellationToken);

    private async Task CheckGoalAsync(Guid? goalId, DateOnly maturityDate, Account account, CancellationToken cancellationToken)
    {
        if (goalId is { } id)
        {
            var goal = await goals.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(SavingsGoal), id);
            GoalPlans.CheckFits(goal, maturityDate, account);
        }
    }

    /// <summary>A GIC of a goal changes the plans of all goals: they share the contribution room.</summary>
    private Task KeepPlansAsync(Guid? goalId, CancellationToken cancellationToken) =>
        goalId is null ? Task.CompletedTask : plans.KeepVersionsAsync(cancellationToken);

    /// <summary>The output of one GIC, with its accounts and its renewal.</summary>
    private async Task<GicOutputDto> OutputAsync(Gic gic, CancellationToken cancellationToken)
    {
        var account = await accounts.GetByIdAsync(gic.AccountId, cancellationToken);
        var cashAccount = gic.CashAccountId is { } cashId ? await accounts.GetByIdAsync(cashId, cancellationToken) : null;
        var renewal = await gics.GetRenewalOfAsync(gic.Id, cancellationToken);
        return ToOutput(gic, account!, cashAccount, Today(), renewal?.Id);
    }

    public async Task<GicLadderReport> GetLadderAsync(CancellationToken cancellationToken = default)
    {
        var today = Today();
        var rungs = Outputs(await gics.GetAllAsync(cancellationToken), today)
            .Where(gic => gic.Status != GicStatus.Matured)
            .ToList();
        var principal = rungs.Sum(r => r.Principal);
        return new GicLadderReport
        {
            AsOf = today,
            Count = rungs.Count,
            TotalPrincipal = principal,
            TotalValue = rungs.Sum(r => r.Value),
            TotalMaturityValue = rungs.Sum(r => r.MaturityValue),
            TotalInterest = rungs.Sum(r => r.TotalInterest),
            AverageRate = rungs.Count == 0 ? null : WeightedRate(rungs.Select(r => (r.Principal, r.Rate))),
            AverageDaysToMaturity = rungs.Count == 0
                ? null
                : (int)decimal.Round(rungs.Sum(r => r.Principal * r.DaysToMaturity) / principal, MidpointRounding.AwayFromZero),
            NextMaturity = rungs.FirstOrDefault(),
            Rungs = rungs,
            Years = Years(rungs.Select(r => (r.MaturityDate, r.Principal, r.MaturityValue))),
        };
    }

    public async Task<List<GicEvent>> GetEventsAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default)
    {
        var first = from ?? Today();
        // The last year of the calendar has no day one year later.
        var last = to ?? (first.Year < DateOnly.MaxValue.Year ? first.AddYears(1) : DateOnly.MaxValue);
        if (last < first)
        {
            throw new InvalidInputException("to", "The last day must not be before the first day.");
        }
        return (await gics.GetAllAsync(cancellationToken))
            // A GIC pays from after its start to its maturity date.
            .Where(gic => gic.StartDate <= last && Terms(gic).MaturityDate >= first)
            .SelectMany(gic => GicCalculator.Payments(Terms(gic))
                .Where(payment => payment.Date >= first && payment.Date <= last)
                .Select(payment => new GicEvent
                {
                    GicId = gic.Id,
                    Issuer = gic.Issuer,
                    AccountId = gic.AccountId,
                    AccountName = gic.Account!.Name,
                    Date = payment.Date,
                    Kind = payment.AtMaturity ? GicEventKind.Maturity : GicEventKind.InterestPayment,
                    Amount = payment.Amount,
                }))
            .OrderBy(e => e.Date).ThenBy(e => e.Issuer, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.GicId)
            .ToList();
    }

    public async Task<GicTaxReport> GetTaxAsync(int? year, CancellationToken cancellationToken = default)
    {
        var taxYear = year ?? Today().Year;
        if (taxYear < GicLimits.FirstStartDate.Year || taxYear > GicLimits.LastStartDate.Year + GicLimits.MaxTermYears)
        {
            throw new InvalidInputException("year",
                $"The year must be from {GicLimits.FirstStartDate.Year} to {GicLimits.LastStartDate.Year + GicLimits.MaxTermYears}.");
        }
        var lines = (await gics.GetAllAsync(cancellationToken))
            .Where(gic => gic.StartDate.Year <= taxYear && Terms(gic).MaturityDate.Year >= taxYear)
            .Select(gic => new GicTaxLine
            {
                GicId = gic.Id,
                Issuer = gic.Issuer,
                AccountName = gic.Account!.Name,
                Plan = gic.Account.Plan,
                Interest = gic.Interest,
                MaturityDate = Terms(gic).MaturityDate,
                Amount = GicCalculator.TaxableInterest(Terms(gic), taxYear),
                Taxable = gic.Account.Plan == RegisteredPlan.None,
            })
            .Where(line => line.Amount != 0m)
            .OrderByDescending(line => line.Taxable).ThenBy(line => line.Issuer, StringComparer.OrdinalIgnoreCase).ThenBy(line => line.MaturityDate)
            .ToList();
        return new GicTaxReport
        {
            Year = taxYear,
            TaxableInterest = lines.Where(line => line.Taxable).Sum(line => line.Amount),
            ShelteredInterest = lines.Where(line => !line.Taxable).Sum(line => line.Amount),
            Gics = lines,
        };
    }

    public async Task<GicInsuranceReport> GetInsuranceAsync(CancellationToken cancellationToken = default)
    {
        var today = Today();
        var limit = GoalPlanner.LimitsOf(await goals.GetLimitsAsync(cancellationToken), today.Year).Limits.DepositInsurance;
        var groups = Outputs(await gics.GetAllAsync(cancellationToken), today)
            // A bond is not a deposit: the CDIC does not insure it.
            .Where(gic => gic.Status != GicStatus.Matured && gic.Kind != GicKind.Bond)
            .GroupBy(gic => (Issuer: GoalPlanner.IssuerKey(gic.Issuer), gic.Plan))
            .Select(group =>
            {
                var maturityValue = group.Sum(gic => gic.MaturityValue);
                return new GicInsuranceGroup
                {
                    // The spelling of the largest GIC names the group.
                    Issuer = GoalPlanner.Spaced(group.OrderByDescending(gic => gic.MaturityValue).ThenBy(gic => gic.StartDate).First().Issuer),
                    Plan = group.Key.Plan,
                    Count = group.Count(),
                    Value = group.Sum(gic => gic.Value),
                    MaturityValue = maturityValue,
                    OverLimit = Math.Max(0m, maturityValue - limit),
                    NearLimit = maturityValue >= limit * GoalPlanner.NearLimit,
                    GicIds = group.Select(gic => gic.Id).ToList(),
                };
            })
            .OrderByDescending(group => group.OverLimit).ThenBy(group => group.Issuer, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Plan)
            .ToList();
        return new GicInsuranceReport { Limit = limit, Groups = groups };
    }

    public async Task<GicReturnsReport> GetReturnsAsync(CancellationToken cancellationToken = default) =>
        GicReturns.Calculate(await gics.GetAllAsync(cancellationToken), Today(),
            new PriceIndexSeries(await prices.GetAllAsync(cancellationToken)));

    public GicLadderPreview PreviewLadder(GicLadderPreviewInputDto input)
    {
        var start = input.StartDate ?? Today();
        var interest = input.Interest ?? GicInterest.CompoundAnnually;
        var amount = input.Amount!.Value;
        // Equal parts in whole cents; the last rung gets the cents that are left.
        var part = decimal.Floor(amount * 100m / input.Rungs.Count) / 100m;
        if (part <= 0m)
        {
            throw new InvalidInputException("amount", "The amount is too small for this number of rungs.");
        }
        var rungs = input.Rungs.Select((rung, index) =>
        {
            var principal = index == input.Rungs.Count - 1 ? amount - (part * (input.Rungs.Count - 1)) : part;
            var maturity = start.AddYears(rung.Years!.Value);
            var amounts = GicCalculator.Calculate(new GicTerms(principal, rung.Rate!.Value, start, maturity, interest), start);
            return new GicLadderPreviewRung
            {
                Years = rung.Years.Value,
                Rate = rung.Rate.Value,
                Principal = principal,
                MaturityDate = maturity,
                MaturityValue = amounts.MaturityValue,
                TotalInterest = amounts.TotalInterest,
                AnnualYield = amounts.AnnualYield,
            };
        }).OrderBy(r => r.MaturityDate).ToList();
        return new GicLadderPreview
        {
            StartDate = start,
            Interest = interest,
            Amount = amount,
            TotalMaturityValue = rungs.Sum(r => r.MaturityValue),
            TotalInterest = rungs.Sum(r => r.TotalInterest),
            AverageRate = WeightedRate(rungs.Select(r => (r.Principal, r.Rate))),
            Rungs = rungs,
            Years = Years(rungs.Select(r => (r.MaturityDate, r.Principal, r.MaturityValue))),
        };
    }

    private DateOnly Today() => DateOnly.FromDateTime(calendar.Today());

    /// <summary>A GIC is held in a savings or investment account: there its plan (TFSA, RRSP, FHSA) is known.</summary>
    private async Task<Account> HoldingAccountAsync(Guid accountId, CancellationToken cancellationToken)
    {
        var account = await accounts.GetByIdAsync(accountId, cancellationToken)
                      ?? throw new InvalidInputException("accountId", "This account does not exist.");
        return account.Type.HoldsSavings()
            ? account
            : throw new InvalidInputException("accountId", "A GIC is held in a savings or investment account.");
    }

    /// <summary>The money of a GIC comes from a chequing or savings account, not the account that holds it.</summary>
    private async Task<Account?> CashAccountAsync(GicInputDto input, CancellationToken cancellationToken)
    {
        if (input.CashAccountId is not { } id)
        {
            return null;
        }
        var account = await accounts.GetByIdAsync(id, cancellationToken)
                      ?? throw new InvalidInputException("cashAccountId", "This account does not exist.");
        if (id == input.AccountId)
        {
            throw new InvalidInputException("cashAccountId", "Choose another account than the one that holds the GIC.");
        }
        if (account.Type is not (AccountType.Chequing or AccountType.Savings))
        {
            throw new InvalidInputException("cashAccountId", "The money of a GIC comes from a chequing or savings account.");
        }
        return account;
    }

    private const string AlreadyRenewed = "This GIC has a renewal already. Delete that renewal to renew the GIC again.";

    /// <summary>The money of a GIC is free on its maturity date: its renewal cannot start before.</summary>
    private static void CheckRenewalStart(DateOnly start, Gic renewed)
    {
        var free = Terms(renewed).MaturityDate;
        if (start < free)
        {
            throw new InvalidInputException("startDate",
                renewed.CashedOn is null
                    ? $"A renewal starts when the GIC matures ({free:yyyy-MM-dd}) or later."
                    : $"A renewal starts when the GIC was cashed ({free:yyyy-MM-dd}) or later.");
        }
    }

    /// <summary>The GICs with their amounts on <paramref name="today"/> and their renewals, in the same order.</summary>
    private static List<GicOutputDto> Outputs(List<Gic> all, DateOnly today)
    {
        var renewals = all.Where(gic => gic.RenewedFromId is not null).ToDictionary(gic => gic.RenewedFromId!.Value, gic => gic.Id);
        return all.Select(gic => ToOutput(gic, gic.Account!, gic.CashAccount, today, renewals.TryGetValue(gic.Id, out var renewal) ? renewal : null)).ToList();
    }

    private static GicTerms Terms(Gic gic) => GicTerms.Of(gic);

    private static void Apply(Gic gic, GicInputDto input)
    {
        gic.AccountId = input.AccountId!.Value;
        gic.Issuer = input.Issuer.Trim();
        gic.Principal = input.Principal!.Value;
        gic.Rate = input.Rate!.Value;
        gic.StartDate = input.StartDate!.Value;
        gic.MaturityDate = input.MaturityDate!.Value;
        gic.Interest = input.Interest ?? GicInterest.CompoundAnnually;
        gic.Cashable = input.Cashable;
        gic.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
        gic.CashAccountId = input.CashAccountId;
        gic.Kind = input.Kind ?? GicKind.Gic;
    }

    private static GicOutputDto ToOutput(Gic gic, Account account, Account? cashAccount, DateOnly today, Guid? renewedToId)
    {
        var amounts = GicCalculator.Calculate(Terms(gic), today);
        return new GicOutputDto
        {
            Id = gic.Id,
            AccountId = gic.AccountId,
            AccountName = account.Name,
            Plan = account.Plan,
            Issuer = gic.Issuer,
            Principal = gic.Principal,
            Rate = gic.Rate,
            StartDate = gic.StartDate,
            MaturityDate = gic.MaturityDate,
            Interest = gic.Interest,
            Cashable = gic.Cashable,
            Kind = gic.Kind,
            CashedOn = gic.CashedOn,
            Note = gic.Note,
            RenewedFromId = gic.RenewedFromId,
            RenewedToId = renewedToId,
            GoalId = gic.GoalId,
            CashAccountId = cashAccount?.Id,
            CashAccountName = cashAccount?.Name,
            Status = amounts.Status,
            TermDays = amounts.TermDays,
            DaysToMaturity = amounts.DaysToMaturity,
            Value = amounts.Value,
            InterestEarned = amounts.InterestEarned,
            InterestPaidOut = amounts.InterestPaidOut,
            MaturityValue = amounts.MaturityValue,
            TotalInterest = amounts.TotalInterest,
            AnnualYield = amounts.AnnualYield,
        };
    }

    private static decimal WeightedRate(IEnumerable<(decimal Principal, decimal Rate)> rungs)
    {
        var all = rungs.ToList();
        return decimal.Round(all.Sum(r => r.Principal * r.Rate) / all.Sum(r => r.Principal), 3, MidpointRounding.AwayFromZero);
    }

    /// <summary>One entry per year from the first maturity to the last, so a chart shows the gaps of the ladder.</summary>
    private static List<GicLadderYear> Years(IEnumerable<(DateOnly Maturity, decimal Principal, decimal MaturityValue)> rungs)
    {
        var byYear = rungs.GroupBy(r => r.Maturity.Year).ToDictionary(g => g.Key, g => g.ToList());
        if (byYear.Count == 0)
        {
            return [];
        }
        return Enumerable.Range(byYear.Keys.Min(), byYear.Keys.Max() - byYear.Keys.Min() + 1)
            .Select(year => byYear.TryGetValue(year, out var matures)
                ? new GicLadderYear { Year = year, Count = matures.Count, Principal = matures.Sum(r => r.Principal), MaturityValue = matures.Sum(r => r.MaturityValue) }
                : new GicLadderYear { Year = year })
            .ToList();
    }
}
