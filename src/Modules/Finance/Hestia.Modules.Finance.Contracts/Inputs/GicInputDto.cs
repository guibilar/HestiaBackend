using System.ComponentModel.DataAnnotations;

namespace Hestia.Modules.Finance.Contracts;

/// <summary>A GIC (guaranteed investment certificate): a principal at a fixed annual rate, from a start date to a maturity date.</summary>
public class GicInputDto : IValidatableObject
{
    /// <summary>The savings or investment account that holds it (its registered plan is the plan of the GIC).</summary>
    [Required]
    public Guid? AccountId { get; set; }

    /// <summary>Who issued it, for example "EQ Bank".</summary>
    [Required, StringLength(TextLimits.GicIssuer, MinimumLength = 1)]
    public string Issuer { get; set; } = string.Empty;

    [Required, Range(typeof(decimal), "0.01", "100000000"), Cents]
    public decimal? Principal { get; set; }

    /// <summary>The annual rate in percent: 4.25 is 4.25% a year.</summary>
    [Required, Range(typeof(decimal), "0", "30")]
    public decimal? Rate { get; set; }

    [Required]
    public DateOnly? StartDate { get; set; }

    /// <summary>After the start date, at most <see cref="GicLimits.MaxTermYears"/> years later.</summary>
    [Required]
    public DateOnly? MaturityDate { get; set; }

    /// <summary>How the interest is paid; <see cref="GicInterest.CompoundAnnually"/> when left out.</summary>
    public GicInterest? Interest { get; set; }

    /// <summary>True when it can be cashed before maturity.</summary>
    public bool Cashable { get; set; }

    /// <summary>A GIC, a term deposit, or a bond; <see cref="GicKind.Gic"/> when left out.</summary>
    public GicKind? Kind { get; set; }

    [StringLength(TextLimits.GicNote)]
    public string? Note { get; set; }

    /// <summary>
    /// The chequing or savings account that the money comes from and goes back to. With it, Finance adds the purchase,
    /// the interest payments and the maturity there as transactions, up to today. Leave it out for no transactions.
    /// </summary>
    public Guid? CashAccountId { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate is { } outside && !GicLimits.IsStartDate(outside))
        {
            yield return new ValidationResult(GicLimits.StartDateMessage, [nameof(StartDate)]);
        }
        else if (StartDate is { } start && MaturityDate is { } maturity)
        {
            if (maturity <= start)
            {
                yield return new ValidationResult("The maturity date must be after the start date.", [nameof(MaturityDate)]);
            }
            else if (maturity > start.AddYears(GicLimits.MaxTermYears))
            {
                yield return new ValidationResult($"The term can be at most {GicLimits.MaxTermYears} years.", [nameof(MaturityDate)]);
            }
        }
        if (Rate is { } rate && decimal.Round(rate, 3) != rate)
        {
            yield return new ValidationResult("The rate can have at most 3 decimal places.", [nameof(Rate)]);
        }
    }
}

/// <summary>The cash out of a cashable GIC before its maturity.</summary>
public class GicCashOutInputDto
{
    /// <summary>The day it was cashed; today when left out.</summary>
    public DateOnly? Date { get; set; }
}

/// <summary>A ladder to try before buying: one amount split equally over GICs of different terms. Nothing is stored.</summary>
public class GicLadderPreviewInputDto : IValidatableObject
{
    /// <summary>The total to invest; each rung gets an equal part (the last one gets the cents that are left).</summary>
    [Required, Range(typeof(decimal), "0.01", "100000000"), Cents]
    public decimal? Amount { get; set; }

    /// <summary>When all rungs start; today when left out.</summary>
    public DateOnly? StartDate { get; set; }

    /// <summary>How the interest is paid; <see cref="GicInterest.CompoundAnnually"/> when left out.</summary>
    public GicInterest? Interest { get; set; }

    /// <summary>One per GIC: its term and its rate.</summary>
    [Required, MinLength(1), MaxLength(GicLimits.MaxRungs)]
    public List<GicLadderRungInputDto> Rungs { get; set; } = [];

    // The rungs are checked here: the validation of the host does not go into the items of a list.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate is { } start && !GicLimits.IsStartDate(start))
        {
            yield return new ValidationResult(GicLimits.StartDateMessage, [nameof(StartDate)]);
        }
        for (var i = 0; i < (Rungs?.Count ?? 0); i++)
        {
            var rung = Rungs![i];
            if (rung?.Years is not (>= 1 and <= GicLimits.MaxTermYears))
            {
                yield return new ValidationResult($"The term of a rung is 1 to {GicLimits.MaxTermYears} years.", [$"{nameof(Rungs)}[{i}].{nameof(GicLadderRungInputDto.Years)}"]);
            }
            if (rung?.Rate is not (>= 0m and <= GicLimits.MaxRate))
            {
                yield return new ValidationResult($"The rate of a rung is 0 to {GicLimits.MaxRate}.", [$"{nameof(Rungs)}[{i}].{nameof(GicLadderRungInputDto.Rate)}"]);
            }
        }
    }
}

public class GicLadderRungInputDto
{
    /// <summary>The term in years.</summary>
    [Required, Range(1, GicLimits.MaxTermYears)]
    public int? Years { get; set; }

    /// <summary>The annual rate in percent.</summary>
    [Required, Range(typeof(decimal), "0", "30")]
    public decimal? Rate { get; set; }
}

public static class GicLimits
{
    public const int MaxTermYears = 10;
    public const int MaxRungs = 20;
    public const int MaxRate = 30;

    /// <summary>The start dates that make sense. Outside them, date arithmetic can also leave the calendar.</summary>
    public static readonly DateOnly FirstStartDate = new(1900, 1, 1);
    public static readonly DateOnly LastStartDate = new(2200, 12, 31);
    public const string StartDateMessage = "The start date must be from 1900 to 2200.";

    public static bool IsStartDate(DateOnly day) => day >= FirstStartDate && day <= LastStartDate;
}
