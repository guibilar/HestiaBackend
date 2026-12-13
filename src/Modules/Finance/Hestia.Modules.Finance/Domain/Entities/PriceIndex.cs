namespace Hestia.Modules.Finance.Domain.Entities;

/// <summary>
/// The Consumer Price Index (CPI) of Canada for one month: what the basket of the month costs, as an index. The real
/// return of the GICs divides each amount by the index of its month. The Bank of Canada publishes the values
/// (<c>InflationRefresh</c>); a value that the user enters fills a month that the bank has not published yet.
/// </summary>
public class PriceIndex
{
    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; set; }

    /// <summary>The index of the month (2002 = 100).</summary>
    public decimal Value { get; set; }

    /// <summary>True for a value that the user entered. The value of the bank replaces it when the bank publishes the month.</summary>
    public bool Manual { get; set; }
}
