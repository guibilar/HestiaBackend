namespace Hestia.Modules.Finance.Contracts;

/// <summary>A savings goal with the figures of its plan today.</summary>
public class GoalOutputDto
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public decimal TargetAmount { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public decimal MonthlyDeposit { get; set; }
    public DateOnly FirstDepositDate { get; set; }
    public decimal StartAmount { get; set; }
    public required string Issuer { get; set; }
    public int BufferDays { get; set; }
    public bool FirstHome { get; set; }
    public bool Archived { get; set; }

    /// <summary>What the plan needs and Hestia does not know. Ask the user; never fill it with a guess.</summary>
    public List<GoalMissingValue> Missing { get; set; } = [];

    public decimal? TotalBeforeTax { get; set; }
    public decimal? TotalAfterTax { get; set; }

    /// <summary>What is missing to the target after tax; 0 when the plan reaches it. Null when it is not known.</summary>
    public decimal? Gap { get; set; }
}

public class GoalMissingValue
{
    /// <summary>For example <c>marginalTaxRate</c>, <c>tfsaRoom</c> or <c>rate.60</c> (the rate of 60 months).</summary>
    public required string Field { get; set; }
    public required string Message { get; set; }

    /// <summary>True when there is no plan without this value. False: only the figures after tax are missing.</summary>
    public bool StopsThePlan { get; set; }
}

/// <summary>
/// The GIC plan of a goal: one GIC for each monthly deposit (one for each account when a deposit is split), the real
/// GICs in place of the deposits that they used, and the totals on the purchase date.
/// </summary>
public class GoalPlan
{
    public required GoalOutputDto Goal { get; set; }

    /// <summary>The same inputs and results always have the same id. Null without a plan.</summary>
    public string? CalculationId { get; set; }

    /// <summary>The day of the calculation.</summary>
    public DateOnly AsOf { get; set; }

    /// <summary>How many monthly deposits there are from the first deposit to the purchase date.</summary>
    public int Deposits { get; set; }
    public decimal TotalDeposited { get; set; }
    public decimal? TotalInterest { get; set; }

    /// <summary>The interest outside a registered plan.</summary>
    public decimal? TaxableInterest { get; set; }

    /// <summary>An estimate: the tax is taken off at the end, but the real tax is due each year.</summary>
    public decimal? Tax { get; set; }

    /// <summary>More each month from the next deposit, in whole dollars, to close the gap. Null without a gap, or when no amount does.</summary>
    public decimal? ExtraMonthlyDeposit { get; set; }

    /// <summary>The first later purchase date that closes the gap with the same deposits. Null without a gap, or when it is more than 10 years later.</summary>
    public DateOnly? LaterPurchaseDate { get; set; }

    /// <summary>What to buy with the next deposit: one for each account.</summary>
    public List<GoalPlanStep> NextSteps { get; set; } = [];

    /// <summary>The real GICs and the planned ones, by date.</summary>
    public List<GoalPlanStep> Steps { get; set; } = [];
    public List<GoalInsuranceGroup> Insurance { get; set; } = [];

    /// <summary>The rates that the plan used.</summary>
    public List<SavingsRateOutputDto> Rates { get; set; } = [];
    public List<GoalWarning> Warnings { get; set; } = [];
    public List<string> Assumptions { get; set; } = [];
}

public class GoalPlanStep
{
    /// <summary>The real GIC; null for a planned one.</summary>
    public Guid? GicId { get; set; }

    /// <summary>The day to buy it, or the day it started.</summary>
    public DateOnly Date { get; set; }
    public RegisteredPlan Plan { get; set; }

    /// <summary>An account with this plan; null when Hestia has none.</summary>
    public Guid? AccountId { get; set; }
    public string? AccountName { get; set; }
    public required string Issuer { get; set; }
    public decimal Amount { get; set; }

    /// <summary>The term of a planned GIC; 0 for the notice account. Null for a real GIC: its dates say it.</summary>
    public int? TermMonths { get; set; }

    /// <summary>The annual rate in percent.</summary>
    public decimal Rate { get; set; }

    /// <summary>Null for the notice account.</summary>
    public DateOnly? MaturityDate { get; set; }

    /// <summary>The value at maturity. For the notice account: the amount.</summary>
    public decimal MaturityValue { get; set; }

    /// <summary>The value on the purchase date, with the interest of the notice account after the maturity. Without the money that went into a renewal.</summary>
    public decimal ValueAtPurchase { get; set; }
    public decimal Interest { get; set; }
}

/// <summary>What the bank holds on the purchase date in one deposit category, with the other GICs and goals at this bank.</summary>
public class GoalInsuranceGroup
{
    public required string Issuer { get; set; }
    public RegisteredPlan Plan { get; set; }
    public decimal Amount { get; set; }
    public decimal Limit { get; set; }
    public decimal OverLimit { get; set; }

    /// <summary>The purchase that brings the category to 95% of the limit; null when it stays below.</summary>
    public DateOnly? NearLimitOn { get; set; }
}

public class GoalWarning
{
    /// <summary><c>staleRates</c>, <c>insurance</c>, <c>unrecordedDeposits</c>, <c>noAccount</c> or <c>buffer</c>.</summary>
    public required string Code { get; set; }
    public required string Message { get; set; }
}

/// <summary>A kept version of a plan, without its steps.</summary>
public class GoalPlanVersionDto
{
    public Guid Id { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CalculationId { get; set; }
    public decimal TargetAmount { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public decimal MonthlyDeposit { get; set; }
    public decimal TotalDeposited { get; set; }
    public decimal? TotalBeforeTax { get; set; }
    public decimal? TotalAfterTax { get; set; }
    public decimal? Gap { get; set; }
}

public class SavingsRateOutputDto
{
    public Guid Id { get; set; }
    public required string Issuer { get; set; }

    /// <summary>0 is the notice account.</summary>
    public int TermMonths { get; set; }
    public decimal Rate { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public string? Source { get; set; }

    /// <summary>More than 7 days old: check the rate before a purchase.</summary>
    public bool Stale { get; set; }
}

public class SavingsProfileDto
{
    public decimal? MarginalTaxRate { get; set; }

    /// <summary>All FHSA deposits before this year; null when not known for this year.</summary>
    public decimal? FhsaDeposits { get; set; }

    /// <summary>This year: the year that the deposits come before.</summary>
    public int Year { get; set; }
}

public class SavingsLimitsDto
{
    public int Year { get; set; }
    public decimal Fhsa { get; set; }
    public decimal Tfsa { get; set; }
    public decimal DepositInsurance { get; set; }

    /// <summary>True when nobody entered the limits of this year: they are the ones of the last known year.</summary>
    public bool Assumed { get; set; }
}
