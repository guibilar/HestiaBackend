namespace Hestia.Modules.Finance.Contracts;

/// <summary>The GICs that are not matured, as a ladder: by maturity, with what matures in each year.</summary>
public class GicLadderReport
{
    /// <summary>The day of the amounts (today in the reporting time zone).</summary>
    public DateOnly AsOf { get; set; }

    public int Count { get; set; }
    public decimal TotalPrincipal { get; set; }

    /// <summary>What the GICs are worth today.</summary>
    public decimal TotalValue { get; set; }

    /// <summary>What they pay at maturity, all together.</summary>
    public decimal TotalMaturityValue { get; set; }

    /// <summary>All interest of their terms.</summary>
    public decimal TotalInterest { get; set; }

    /// <summary>The average annual rate in percent, weighted by principal; null without GICs.</summary>
    public decimal? AverageRate { get; set; }

    /// <summary>The average days to maturity, weighted by principal; null without GICs.</summary>
    public int? AverageDaysToMaturity { get; set; }

    /// <summary>The GIC that matures first; null without GICs.</summary>
    public GicOutputDto? NextMaturity { get; set; }

    /// <summary>The GICs, by maturity date.</summary>
    public List<GicOutputDto> Rungs { get; set; } = [];

    /// <summary>One per year from the first maturity to the last (a year without maturities has zeros).</summary>
    public List<GicLadderYear> Years { get; set; } = [];
}

/// <summary>What matures in one calendar year.</summary>
public class GicLadderYear
{
    public int Year { get; set; }
    public int Count { get; set; }
    public decimal Principal { get; set; }
    public decimal MaturityValue { get; set; }
}

/// <summary>A ladder that was calculated and not stored.</summary>
public class GicLadderPreview
{
    public DateOnly StartDate { get; set; }
    public GicInterest Interest { get; set; }
    public decimal Amount { get; set; }
    public decimal TotalMaturityValue { get; set; }
    public decimal TotalInterest { get; set; }

    /// <summary>The average annual rate in percent, weighted by principal.</summary>
    public decimal AverageRate { get; set; }

    public List<GicLadderPreviewRung> Rungs { get; set; } = [];
    public List<GicLadderYear> Years { get; set; } = [];
}

public class GicLadderPreviewRung
{
    public int Years { get; set; }
    public decimal Rate { get; set; }
    public decimal Principal { get; set; }
    public DateOnly MaturityDate { get; set; }
    public decimal MaturityValue { get; set; }
    public decimal TotalInterest { get; set; }
    public decimal AnnualYield { get; set; }
}

/// <summary>What a payment of the issuer of a GIC is.</summary>
public enum GicEventKind
{
    /// <summary>The interest of a period of a GIC that pays its interest out.</summary>
    InterestPayment,

    /// <summary>The maturity: the principal, and the interest that was not paid before.</summary>
    Maturity,
}

/// <summary>A payment of the issuer of a GIC on a day: past or to come.</summary>
public class GicEvent
{
    public Guid GicId { get; set; }
    public required string Issuer { get; set; }
    public Guid AccountId { get; set; }
    public required string AccountName { get; set; }
    public DateOnly Date { get; set; }
    public GicEventKind Kind { get; set; }

    /// <summary>What the issuer pays on that day.</summary>
    public decimal Amount { get; set; }
}

/// <summary>
/// The GIC interest that is income of a calendar year under the Canadian rules: paid-out interest in the year it is
/// paid, other interest on each anniversary of the start (annual accrual) and at maturity. Interest in a TFSA, RRSP or
/// FHSA is not taxed in the year: it is listed apart.
/// </summary>
public class GicTaxReport
{
    public int Year { get; set; }

    /// <summary>The interest of the GICs outside a registered plan: what a T5 slip of the issuers shows.</summary>
    public decimal TaxableInterest { get; set; }

    /// <summary>The interest of the GICs in a TFSA, RRSP or FHSA.</summary>
    public decimal ShelteredInterest { get; set; }

    /// <summary>Each GIC with interest in the year, the taxable ones first, then by issuer.</summary>
    public List<GicTaxLine> Gics { get; set; } = [];
}

/// <summary>The interest of one GIC in the year of a <see cref="GicTaxReport"/>.</summary>
public class GicTaxLine
{
    public Guid GicId { get; set; }
    public required string Issuer { get; set; }
    public required string AccountName { get; set; }
    public RegisteredPlan Plan { get; set; }
    public GicInterest Interest { get; set; }
    public DateOnly MaturityDate { get; set; }

    /// <summary>The interest that is income of the year.</summary>
    public decimal Amount { get; set; }

    /// <summary>False in a registered plan.</summary>
    public bool Taxable { get; set; }
}

/// <summary>
/// The GICs that are not matured, by issuer and by registered plan, against the limit of the Canada Deposit Insurance
/// Corporation (CDIC): 100,000 dollars of principal and interest for each depositor, at each member institution, in each
/// category (a TFSA, an RRSP, an FHSA, and deposits outside a plan are separate categories). The module cannot know
/// the other deposits at an issuer, or whether an issuer is a CDIC member: a credit union has provincial insurance.
/// </summary>
public class GicInsuranceReport
{
    /// <summary>The CDIC limit for each group.</summary>
    public decimal Limit { get; set; }

    /// <summary>The groups above the limit first (most over first), then by issuer.</summary>
    public List<GicInsuranceGroup> Groups { get; set; } = [];
}

/// <summary>The GICs of one issuer in one category.</summary>
public class GicInsuranceGroup
{
    /// <summary>The issuer as the first GIC of the group names it. Names that differ only in case or spaces are one issuer.</summary>
    public required string Issuer { get; set; }
    public RegisteredPlan Plan { get; set; }
    public int Count { get; set; }

    /// <summary>What the GICs are worth today (the principal of a GIC that is not bought yet).</summary>
    public decimal Value { get; set; }

    /// <summary>What they pay at maturity: the most that the group holds.</summary>
    public decimal MaturityValue { get; set; }

    /// <summary>The part of the maturity value above the limit, 0 when the group is within it.</summary>
    public decimal OverLimit { get; set; }

    /// <summary>True from 95% of the limit.</summary>
    public bool NearLimit { get; set; }

    public List<Guid> GicIds { get; set; } = [];
}
