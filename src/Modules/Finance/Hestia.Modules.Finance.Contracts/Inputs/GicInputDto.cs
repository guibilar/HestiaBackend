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

    [StringLength(TextLimits.GicNote)]
    public string? Note { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartDate is { } start && MaturityDate is { } maturity)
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

/// <summary>A ladder to try before buying: one amount split equally over GICs of different terms. Nothing is stored.</summary>
public class GicLadderPreviewInputDto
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
}
