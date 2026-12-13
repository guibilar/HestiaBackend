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
    public string? Note { get; set; }

    /// <summary>
    /// The GIC that this one renews: the money of that GIC went into this one at its maturity. Null for a GIC bought with
    /// new money. A GIC has at most one renewal.
    /// </summary>
    public Guid? RenewedFromId { get; set; }
}
