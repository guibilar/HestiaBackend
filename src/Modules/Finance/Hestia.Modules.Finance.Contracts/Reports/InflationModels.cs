namespace Hestia.Modules.Finance.Contracts;

/// <summary>
/// The Consumer Price Index (CPI) of Canada that the real returns use: the total CPI of Statistics Canada, as the Bank of
/// Canada publishes it (series V41690973, 2002 = 100), and the months that the user entered.
/// </summary>
public class InflationReport
{
    /// <summary>Where the values come from: "Bank of Canada".</summary>
    public required string Source { get; set; }

    /// <summary>The series of the source.</summary>
    public required string Series { get; set; }

    /// <summary>The last month with a value; null without values.</summary>
    public DateOnly? LastMonth { get; set; }

    /// <summary>The inflation of the 12 months to <see cref="LastMonth"/> in percent; null without the value of a year before.</summary>
    public decimal? AnnualRate { get; set; }

    /// <summary>When the values last came from the source; null when they have not come since the host started.</summary>
    public DateTimeOffset? LastRefresh { get; set; }

    /// <summary>Why the last attempt to read the source failed; null when it worked.</summary>
    public string? LastError { get; set; }

    /// <summary>All months, newest first.</summary>
    public List<PriceIndexMonth> Months { get; set; } = [];
}

/// <summary>The CPI of one month.</summary>
public class PriceIndexMonth
{
    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; set; }

    public decimal Value { get; set; }

    /// <summary>True for a value that the user entered.</summary>
    public bool Manual { get; set; }

    /// <summary>The inflation of the 12 months to this month in percent; null without the value of a year before.</summary>
    public decimal? AnnualRate { get; set; }
}

/// <summary>
/// What the GICs earned a year: the nominal return (XIRR of the money in and out, with what an active GIC is worth today
/// as money out), the inflation of the same time, and the real return (the same XIRR with each amount in the money of
/// today, by the CPI). A month without a CPI value uses the value of the last month before it. GICs that are not bought
/// yet are not in it.
/// </summary>
public class GicReturnsReport
{
    /// <summary>The day of the amounts (today in the reporting time zone).</summary>
    public DateOnly AsOf { get; set; }

    /// <summary>The last month with a CPI value; null without values.</summary>
    public DateOnly? InflationTo { get; set; }

    /// <summary>All GICs together; null without a GIC that is bought.</summary>
    public GicReturn? Total { get; set; }

    /// <summary>Each GIC that is bought, by maturity date.</summary>
    public List<GicReturnLine> Gics { get; set; } = [];
}

/// <summary>A return over a time, in percent a year.</summary>
public class GicReturn
{
    /// <summary>The first day of the money: the start of the first GIC.</summary>
    public DateOnly From { get; set; }

    /// <summary>The last day: the maturity date, or today for a GIC that is active.</summary>
    public DateOnly To { get; set; }

    /// <summary>The nominal return a year; null when the time is shorter than a day.</summary>
    public decimal? Nominal { get; set; }

    /// <summary>The inflation a year over the same time; null when the time starts before the first month with a CPI value.</summary>
    public decimal? Inflation { get; set; }

    /// <summary>The return a year after inflation; null like <see cref="Inflation"/>.</summary>
    public decimal? Real { get; set; }
}

/// <summary>The return of one GIC.</summary>
public class GicReturnLine : GicReturn
{
    public Guid GicId { get; set; }
    public required string Issuer { get; set; }
    public required string AccountName { get; set; }
    public GicStatus Status { get; set; }
    public decimal Principal { get; set; }
}
