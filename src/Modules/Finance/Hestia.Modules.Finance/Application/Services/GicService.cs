using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Modules.Finance.Domain.Exceptions;
using Hestia.Platform.Exceptions;

namespace Hestia.Modules.Finance.Application.Services;

public class GicService(IGicRepository gics, IAccountRepository accounts, ReportingCalendar calendar) : IGicService
{
    public async Task<List<GicOutputDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var today = Today();
        return Outputs(await gics.GetAllAsync(cancellationToken), today);
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        await gics.GetByIdAsync(id, cancellationToken) is not null;

    public async Task<GicOutputDto> AddAsync(GicInputDto input, CancellationToken cancellationToken = default)
    {
        var account = await HoldingAccountAsync(input.AccountId!.Value, cancellationToken);
        var gic = new Gic { Id = Guid.CreateVersion7(), Issuer = input.Issuer.Trim() };
        Apply(gic, input);
        await gics.AddAsync(gic, cancellationToken);
        return ToOutput(gic, account, Today(), renewedToId: null);
    }

    public async Task<GicOutputDto> RenewAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default)
    {
        var renewed = await gics.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Gic), id);
        if (await gics.GetRenewalOfAsync(id, cancellationToken) is not null)
        {
            throw new ConflictException(AlreadyRenewed);
        }
        var account = await HoldingAccountAsync(input.AccountId!.Value, cancellationToken);
        CheckRenewalStart(input.StartDate!.Value, renewed);
        var gic = new Gic { Id = Guid.CreateVersion7(), Issuer = input.Issuer.Trim(), RenewedFromId = renewed.Id };
        Apply(gic, input);
        try
        {
            await gics.AddAsync(gic, cancellationToken);
        }
        catch (DuplicateEntityException)
        {
            // A request at the same time renewed the GIC first (the unique index on the renewed GIC).
            throw new ConflictException(AlreadyRenewed);
        }
        return ToOutput(gic, account, Today(), renewedToId: null);
    }

    public async Task<GicOutputDto> UpdateAsync(Guid id, GicInputDto input, CancellationToken cancellationToken = default)
    {
        var gic = await gics.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Gic), id);
        var account = await HoldingAccountAsync(input.AccountId!.Value, cancellationToken);
        var renewal = await gics.GetRenewalOfAsync(id, cancellationToken);
        if (renewal is not null && input.MaturityDate!.Value > renewal.StartDate)
        {
            throw new InvalidInputException("maturityDate",
                $"The renewal of this GIC starts on {renewal.StartDate:yyyy-MM-dd}. The maturity date must not be after that day.");
        }
        if (gic.RenewedFromId is { } renewedId && await gics.GetByIdAsync(renewedId, cancellationToken) is { } renewed)
        {
            CheckRenewalStart(input.StartDate!.Value, renewed);
        }
        Apply(gic, input);
        await gics.SaveChangesAsync(cancellationToken);
        return ToOutput(gic, account, Today(), renewal?.Id);
    }

    public async Task RemoveAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var gic = await gics.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Gic), id);
        // The renewal stays, as a GIC bought with new money.
        if (await gics.GetRenewalOfAsync(id, cancellationToken) is { } renewal)
        {
            renewal.RenewedFromId = null;
        }
        await gics.RemoveAsync(gic, cancellationToken);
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
            .Where(gic => gic.StartDate <= last && gic.MaturityDate >= first)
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
            .Where(gic => gic.StartDate.Year <= taxYear && gic.MaturityDate.Year >= taxYear)
            .Select(gic => new GicTaxLine
            {
                GicId = gic.Id,
                Issuer = gic.Issuer,
                AccountName = gic.Account!.Name,
                Plan = gic.Account.Plan,
                Interest = gic.Interest,
                MaturityDate = gic.MaturityDate,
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
        var groups = Outputs(await gics.GetAllAsync(cancellationToken), today)
            .Where(gic => gic.Status != GicStatus.Matured)
            .GroupBy(gic => (Issuer: IssuerKey(gic.Issuer), gic.Plan))
            .Select(group =>
            {
                var maturityValue = group.Sum(gic => gic.MaturityValue);
                return new GicInsuranceGroup
                {
                    // The spelling of the largest GIC names the group.
                    Issuer = Spaced(group.OrderByDescending(gic => gic.MaturityValue).ThenBy(gic => gic.StartDate).First().Issuer),
                    Plan = group.Key.Plan,
                    Count = group.Count(),
                    Value = group.Sum(gic => gic.Value),
                    MaturityValue = maturityValue,
                    OverLimit = Math.Max(0m, maturityValue - DepositInsuranceLimit),
                    GicIds = group.Select(gic => gic.Id).ToList(),
                };
            })
            .OrderByDescending(group => group.OverLimit).ThenBy(group => group.Issuer, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Plan)
            .ToList();
        return new GicInsuranceReport { Limit = DepositInsuranceLimit, Groups = groups };
    }

    /// <summary>The CDIC limit for each depositor, member institution and category.</summary>
    public const decimal DepositInsuranceLimit = 100_000m;

    /// <summary>"EQ  Bank" and "eq bank" are one issuer.</summary>
    private static string IssuerKey(string issuer) => Spaced(issuer).ToUpperInvariant();

    private static string Spaced(string issuer) =>
        string.Join(' ', issuer.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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

    private const string AlreadyRenewed = "This GIC has a renewal already. Delete that renewal to renew the GIC again.";

    /// <summary>The money of a GIC is free on its maturity date: its renewal cannot start before.</summary>
    private static void CheckRenewalStart(DateOnly start, Gic renewed)
    {
        if (start < renewed.MaturityDate)
        {
            throw new InvalidInputException("startDate",
                $"A renewal starts when the GIC matures ({renewed.MaturityDate:yyyy-MM-dd}) or later.");
        }
    }

    /// <summary>The GICs with their amounts on <paramref name="today"/> and their renewals, in the same order.</summary>
    private static List<GicOutputDto> Outputs(List<Gic> all, DateOnly today)
    {
        var renewals = all.Where(gic => gic.RenewedFromId is not null).ToDictionary(gic => gic.RenewedFromId!.Value, gic => gic.Id);
        return all.Select(gic => ToOutput(gic, gic.Account!, today, renewals.TryGetValue(gic.Id, out var renewal) ? renewal : null)).ToList();
    }

    private static GicTerms Terms(Gic gic) => new(gic.Principal, gic.Rate, gic.StartDate, gic.MaturityDate, gic.Interest);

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
    }

    private static GicOutputDto ToOutput(Gic gic, Account account, DateOnly today, Guid? renewedToId)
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
            Note = gic.Note,
            RenewedFromId = gic.RenewedFromId,
            RenewedToId = renewedToId,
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
