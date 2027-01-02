namespace Hestia.Modules.Finance.Domain.Entities;

/// <summary>
/// An amount to have on a purchase date, saved with one deposit a month. <c>GoalPlanner</c> makes the GIC plan of the
/// goal from it; only the GICs that were bought are stored (<see cref="Gic.GoalId"/>).
/// </summary>
public class SavingsGoal : BaseEntity
{
    public required string Name { get; set; }
    public decimal TargetAmount { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public decimal MonthlyDeposit { get; set; }
    public DateOnly FirstDepositDate { get; set; }

    /// <summary>Money that is saved already. It goes in with the first deposit.</summary>
    public decimal StartAmount { get; set; }

    /// <summary>The bank whose rates the plan uses.</summary>
    public required string Issuer { get; set; }

    /// <summary>A GIC matures at least this number of business days before the purchase date.</summary>
    public int BufferDays { get; set; }

    /// <summary>The goal is a first home: only then can the plan use the FHSA.</summary>
    public bool FirstHome { get; set; }

    public bool Archived { get; set; }
}

/// <summary>The plan of a goal at one time, with its inputs and its rates. It never changes.</summary>
public class GoalPlanVersion : BaseEntity
{
    public Guid GoalId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CalculationId { get; set; }

    /// <summary>The plan (<c>GoalPlan</c>) as JSON.</summary>
    public required string Plan { get; set; }
}

/// <summary>The rate that a bank pays for a term, from a day on.</summary>
public class SavingsRate : BaseEntity
{
    public required string Issuer { get; set; }

    /// <summary>The issuer without differences of case and spaces.</summary>
    public required string IssuerKey { get; set; }

    /// <summary>The term of the GIC; 0 is the notice account.</summary>
    public int TermMonths { get; set; }

    /// <summary>The annual rate in percent.</summary>
    public decimal Rate { get; set; }

    /// <summary>The day on which the bank had this rate.</summary>
    public DateOnly EffectiveDate { get; set; }
    public string? Source { get; set; }
}

/// <summary>What the plans need to know about the person. One row.</summary>
public class SavingsProfile : BaseEntity
{
    public static readonly Guid TheId = new("0b6f9a52-6c0e-4b0c-9f6a-2d1f0f6f5a01");

    /// <summary>In percent; null when not given.</summary>
    public decimal? MarginalTaxRate { get; set; }

    /// <summary>All FHSA deposits before January 1 of <see cref="FhsaDepositsYear"/>; null when not given.</summary>
    public decimal? FhsaDeposits { get; set; }
    public int? FhsaDepositsYear { get; set; }
}

/// <summary>The limits of a calendar year. A later year without a row uses the last one, as an assumption.</summary>
public class SavingsLimits
{
    public int Year { get; set; }
    public decimal Fhsa { get; set; }
    public decimal Tfsa { get; set; }

    /// <summary>For each depositor, bank and category.</summary>
    public decimal DepositInsurance { get; set; }
}
