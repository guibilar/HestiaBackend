namespace Hestia.Modules.Finance.Contracts;

/// <summary>A GIC with its amounts on the day of the answer (<see cref="GicLadderReport.AsOf"/> in the ladder).</summary>
public class GicOutputDto
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;

    /// <summary>The registered plan of its account.</summary>
    public RegisteredPlan Plan { get; set; }

    public string Issuer { get; set; } = string.Empty;
    public decimal Principal { get; set; }

    /// <summary>The annual rate in percent.</summary>
    public decimal Rate { get; set; }

    public DateOnly StartDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public GicInterest Interest { get; set; }
    public bool Cashable { get; set; }

    /// <summary>A GIC, a term deposit, or a bond.</summary>
    public GicKind Kind { get; set; }

    /// <summary>
    /// The day that it was cashed before its maturity, or null. Its amounts (status, value, maturity value, interest) are
    /// then the ones of a term that ends on that day; <see cref="MaturityDate"/> stays the one it was bought with.
    /// </summary>
    public DateOnly? CashedOn { get; set; }

    public string? Note { get; set; }

    /// <summary>The GIC that this one renews, or null for a GIC bought with new money.</summary>
    public Guid? RenewedFromId { get; set; }

    /// <summary>The GIC that renews this one, or null: at maturity the money comes back.</summary>
    public Guid? RenewedToId { get; set; }

    /// <summary>
    /// The chequing or savings account that the money comes from and goes back to, or null. Finance adds the purchase,
    /// the interest payments and the maturity there as transactions.
    /// </summary>
    public Guid? CashAccountId { get; set; }

    public string? CashAccountName { get; set; }

    public GicStatus Status { get; set; }

    /// <summary>The days from the start to the maturity.</summary>
    public int TermDays { get; set; }

    /// <summary>The days from today to the maturity date, also for a GIC that has not started; 0 when matured.</summary>
    public int DaysToMaturity { get; set; }

    /// <summary>What it is worth today: the principal and the interest that is earned and not paid out.</summary>
    public decimal Value { get; set; }

    /// <summary>The interest earned to today, paid out or not.</summary>
    public decimal InterestEarned { get; set; }

    /// <summary>The part of <see cref="InterestEarned"/> that the issuer paid out already (the paid-out kinds only).</summary>
    public decimal InterestPaidOut { get; set; }

    /// <summary>What the issuer pays at maturity: the principal and the interest not paid out before.</summary>
    public decimal MaturityValue { get; set; }

    /// <summary>All interest of the term.</summary>
    public decimal TotalInterest { get; set; }

    /// <summary>The effective annual yield in percent (above the rate when the interest compounds more than once a year).</summary>
    public decimal AnnualYield { get; set; }

    /// <summary>The savings goal that it counts for, or null.</summary>
    public Guid? GoalId { get; set; }
}
