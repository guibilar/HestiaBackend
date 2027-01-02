using System.ComponentModel.DataAnnotations;

namespace Hestia.Modules.Finance.Contracts;

/// <summary>A savings goal: an amount to have on a purchase date, with one deposit a month.</summary>
public class GoalInputDto : IValidatableObject
{
    [Required, StringLength(TextLimits.GoalName, MinimumLength = 1)]
    public string Name { get; set; } = string.Empty;

    [Required, Range(typeof(decimal), "0.01", "100000000"), Cents]
    public decimal? TargetAmount { get; set; }

    [Required]
    public DateOnly? PurchaseDate { get; set; }

    [Required, Range(typeof(decimal), "0", "10000000"), Cents]
    public decimal? MonthlyDeposit { get; set; }

    /// <summary>Before the purchase date. The other deposits are on the same day of the next months.</summary>
    [Required]
    public DateOnly? FirstDepositDate { get; set; }

    /// <summary>Money that is saved already and goes in with the first deposit; 0 when left out.</summary>
    [Range(typeof(decimal), "0", "100000000"), Cents]
    public decimal? StartAmount { get; set; }

    /// <summary>The bank whose rates the plan uses, for example "EQ Bank".</summary>
    [Required, StringLength(TextLimits.GicIssuer, MinimumLength = 1)]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>A GIC matures at least this number of business days before the purchase; 5 when left out.</summary>
    [Range(0, 60)]
    public int? BufferDays { get; set; }

    /// <summary>The goal is a first home. Only then the plan uses the FHSA.</summary>
    public bool FirstHome { get; set; }

    public bool Archived { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FirstDepositDate is { } first && !GicLimits.IsStartDate(first))
        {
            yield return new ValidationResult(GicLimits.StartDateMessage, [nameof(FirstDepositDate)]);
        }
        else if (FirstDepositDate is { } start && PurchaseDate is { } purchase)
        {
            if (purchase <= start)
            {
                yield return new ValidationResult("The purchase date must be after the first deposit date.", [nameof(PurchaseDate)]);
            }
            else if (purchase > start.AddYears(GoalLimits.MaxYears))
            {
                yield return new ValidationResult($"The purchase date can be at most {GoalLimits.MaxYears} years after the first deposit.", [nameof(PurchaseDate)]);
            }
        }
        if (MonthlyDeposit is 0m && StartAmount is null or 0m)
        {
            yield return new ValidationResult("Enter a monthly deposit or a start amount.", [nameof(MonthlyDeposit)]);
        }
    }
}

/// <summary>The rates of one bank on a day. A rate that the bank has already for that day is replaced.</summary>
public class SavingsRatesInputDto : IValidatableObject
{
    [Required, StringLength(TextLimits.GicIssuer, MinimumLength = 1)]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>The day on which the bank had these rates; today when left out. Not after today.</summary>
    public DateOnly? EffectiveDate { get; set; }

    /// <summary>Where the rates come from, for example the address of the page of the bank.</summary>
    [StringLength(TextLimits.RateSource)]
    public string? Source { get; set; }

    [Required, MinLength(1)]
    public List<TermRateInputDto> Rates { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (EffectiveDate is { } day && !GicLimits.IsStartDate(day))
        {
            yield return new ValidationResult("The date must be from 1900 to 2200.", [nameof(EffectiveDate)]);
        }
        for (var i = 0; i < (Rates?.Count ?? 0); i++)
        {
            var rate = Rates![i];
            if (rate?.TermMonths is not { } term || (term != GoalLimits.Notice && !GoalLimits.Terms.Contains(term)))
            {
                yield return new ValidationResult("The term is 3, 6, 9, 12, 24, 36, 48 or 60 months, or 0 for the notice account.",
                    [$"{nameof(Rates)}[{i}].{nameof(TermRateInputDto.TermMonths)}"]);
            }
            if (rate?.Rate is not (>= 0m and <= GicLimits.MaxRate) || decimal.Round(rate.Rate.Value, 3) != rate.Rate)
            {
                yield return new ValidationResult($"The rate is 0 to {GicLimits.MaxRate}, with at most 3 decimal places.",
                    [$"{nameof(Rates)}[{i}].{nameof(TermRateInputDto.Rate)}"]);
            }
        }
        if (Rates?.GroupBy(rate => rate?.TermMonths).Any(group => group.Count() > 1) == true)
        {
            yield return new ValidationResult("Give each term one time.", [nameof(Rates)]);
        }
    }
}

public class TermRateInputDto
{
    /// <summary>3, 6, 9, 12, 24, 36, 48 or 60; 0 is the notice account.</summary>
    [Required]
    public int? TermMonths { get; set; }

    /// <summary>The annual rate in percent: 3.75 is 3.75% a year.</summary>
    [Required]
    public decimal? Rate { get; set; }
}

public class SavingsProfileInputDto
{
    /// <summary>In percent: 30 is 30%. Null: not known, so the plans have no total after tax.</summary>
    [Range(typeof(decimal), "0", "60")]
    public decimal? MarginalTaxRate { get; set; }

    /// <summary>All deposits into an FHSA before this year. Null: not known.</summary>
    [Range(typeof(decimal), "0", "40000"), Cents]
    public decimal? FhsaDeposits { get; set; }
}

public class SavingsLimitsInputDto
{
    [Required, Range(typeof(decimal), "0", "1000000"), Cents]
    public decimal? Fhsa { get; set; }

    [Required, Range(typeof(decimal), "0", "1000000"), Cents]
    public decimal? Tfsa { get; set; }

    [Required, Range(typeof(decimal), "1", "100000000"), Cents]
    public decimal? DepositInsurance { get; set; }
}

/// <summary>The goal of a GIC.</summary>
public class GicGoalInputDto
{
    /// <summary>Null takes the GIC off its goal.</summary>
    public Guid? GoalId { get; set; }
}

public static class GoalLimits
{
    public const int MaxYears = 30;
    public const int DefaultBufferDays = 5;

    /// <summary>The term of the notice account.</summary>
    public const int Notice = 0;

    /// <summary>The terms in months that a plan can use, shortest first.</summary>
    public static readonly IReadOnlyList<int> Terms = [3, 6, 9, 12, 24, 36, 48, 60];

    /// <summary>Rates that are older need a check before a purchase.</summary>
    public const int FreshDays = 7;
}
