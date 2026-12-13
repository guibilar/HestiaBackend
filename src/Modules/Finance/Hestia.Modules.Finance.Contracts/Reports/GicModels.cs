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
