using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Domain.Entities;

/// <summary>
/// A GIC (guaranteed investment certificate): a principal at a fixed annual rate from a start date to a maturity date.
/// Its terms are fixed, so its value on any day is calculated (<c>GicCalculator</c>), not entered.
/// </summary>
public class Gic : BaseEntity
{
    /// <summary>The savings or investment account that holds it.</summary>
    public Guid AccountId { get; set; }
    public Account? Account { get; set; }

    public required string Issuer { get; set; }
    public decimal Principal { get; set; }

    /// <summary>The annual rate in percent (4.25 is 4.25%).</summary>
    public decimal Rate { get; set; }

    public DateOnly StartDate { get; set; }
    public DateOnly MaturityDate { get; set; }
    public GicInterest Interest { get; set; }
    public bool Cashable { get; set; }

    /// <summary>A GIC, a term deposit, or a bond. Only the deposits count against the CDIC limit.</summary>
    public GicKind Kind { get; set; }

    /// <summary>
    /// The day that a cashable GIC was cashed before its maturity, or null. From that day on it is paid out: its amounts
    /// are the ones of a term that ends on that day (<c>GicTerms.Of</c>). The maturity date stays as it was bought.
    /// </summary>
    public DateOnly? CashedOn { get; set; }
    public string? Note { get; set; }

    /// <summary>
    /// The GIC that this one renews: the money of that GIC went into this one at its maturity. Null for a GIC bought with
    /// new money. A GIC has at most one renewal.
    /// </summary>
    public Guid? RenewedFromId { get; set; }

    /// <summary>
    /// The chequing or savings account that the money comes from and goes back to. With it, Finance adds the purchase,
    /// the interest payments and the maturity to that account as transactions (<c>GicCash</c>). Null: no transactions.
    /// </summary>
    public Guid? CashAccountId { get; set; }
    public Account? CashAccount { get; set; }

    /// <summary>The savings goal that it counts for (<see cref="SavingsGoal"/>), or null.</summary>
    public Guid? GoalId { get; set; }
}
