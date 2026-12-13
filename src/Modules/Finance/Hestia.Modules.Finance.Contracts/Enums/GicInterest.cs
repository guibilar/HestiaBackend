namespace Hestia.Modules.Finance.Contracts;

/// <summary>How a GIC pays its interest. The rate is always the annual rate.</summary>
public enum GicInterest
{
    /// <summary>Simple interest on the principal, paid with the principal at maturity.</summary>
    Simple,

    /// <summary>Added to the value once a year; paid with the principal at maturity.</summary>
    CompoundAnnually,

    /// <summary>Added to the value every six months; paid with the principal at maturity.</summary>
    CompoundSemiAnnually,

    /// <summary>Added to the value every month; paid with the principal at maturity.</summary>
    CompoundMonthly,

    /// <summary>Paid out every month; the value stays the principal.</summary>
    PaidMonthly,

    /// <summary>Paid out every year; the value stays the principal.</summary>
    PaidAnnually,
}

/// <summary>Where a GIC is in its term on a day.</summary>
public enum GicStatus
{
    /// <summary>It starts after the day.</summary>
    Upcoming,

    /// <summary>It earns interest.</summary>
    Active,

    /// <summary>The day is its maturity date or later: the issuer paid it out.</summary>
    Matured,
}
