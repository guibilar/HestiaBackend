namespace Hestia.Modules.Finance.Contracts;

/// <summary>What a fixed-rate certificate is. The interest rules are the same for all kinds.</summary>
public enum GicKind
{
    /// <summary>A guaranteed investment certificate: a deposit, insured by the CDIC at a member institution.</summary>
    Gic,

    /// <summary>A term deposit: a deposit like a GIC, insured the same way.</summary>
    TermDeposit,

    /// <summary>A bond (a government or a corporate bond, held to maturity): not a deposit, so the CDIC does not insure it.</summary>
    Bond,
}
