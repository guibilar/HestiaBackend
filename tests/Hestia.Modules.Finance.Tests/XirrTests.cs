using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Tests;

/// <summary>The XIRR of amounts on days, and the CPI of a day.</summary>
public class XirrTests
{
    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void OneYear_GivesTheGrowthOfTheYear()
    {
        // 365 days: 1,000 becomes 1,050.
        Assert.Equal(5.00m, Xirr.Rate([(Day(2026, 1, 1), -1_000m), (Day(2027, 1, 1), 1_050m)]));
    }

    [Fact]
    public void TwoYearsOfCompoundInterest_GiveTheRateOfEachYear()
    {
        // 730 days: 10,000 x 1.05 x 1.05 = 11,025.
        Assert.Equal(5.00m, Xirr.Rate([(Day(2021, 1, 15), -10_000m), (Day(2023, 1, 15), 11_025m)]));
    }

    [Fact]
    public void InterestPaidEachMonth_EarnsMoreThanTheRate()
    {
        // 6% paid monthly: 50 each month, as 0.5% a month, is about 1.005^12 - 1 = 6.17% a year.
        var amounts = new List<(DateOnly, decimal)> { (Day(2026, 1, 1), -10_000m) };
        amounts.AddRange(Enumerable.Range(1, 11).Select(month => (Day(2026, 1, 1).AddMonths(month), 50m)));
        amounts.Add((Day(2027, 1, 1), 10_050m));

        var rate = Xirr.Rate(amounts)!.Value;

        Assert.InRange(rate, 6.1m, 6.2m);
    }

    [Fact]
    public void ALoss_GivesANegativeRate()
    {
        Assert.Equal(-10.00m, Xirr.Rate([(Day(2026, 1, 1), -1_000m), (Day(2027, 1, 1), 900m)]));
    }

    [Fact]
    public void AmountsOfOneDay_AreAddedUp()
    {
        // A renewal: the maturity of one GIC and the purchase of the next are one amount of 0 on that day.
        Assert.Equal(5.00m, Xirr.Rate(
        [
            (Day(2025, 1, 1), -1_000m), (Day(2026, 1, 1), 1_050m), (Day(2026, 1, 1), -1_050m), (Day(2027, 1, 1), 1_102.50m),
        ]));
    }

    [Theory]
    [InlineData(-1_000, -50)]
    [InlineData(1_000, 50)]
    public void AmountsOfOneSign_HaveNoRate(int first, int second)
    {
        Assert.Null(Xirr.Rate([(Day(2026, 1, 1), first), (Day(2027, 1, 1), second)]));
    }

    [Fact]
    public void AmountsOnOneDay_HaveNoRate()
    {
        Assert.Null(Xirr.Rate([(Day(2026, 1, 1), -1_000m), (Day(2026, 1, 1), 1_000m)]));
        Assert.Null(Xirr.Rate([]));
    }

    [Fact]
    public void TheCpiOfADay_IsTheValueOfItsMonth_OrOfTheLastMonthBeforeIt()
    {
        var series = new PriceIndexSeries(
        [
            new PriceIndex { Month = Day(2025, 9, 1), Value = 160m },
            new PriceIndex { Month = Day(2026, 9, 1), Value = 164m },
            new PriceIndex { Month = Day(2026, 7, 1), Value = 163m },
        ]);

        Assert.Equal(Day(2026, 9, 1), series.LastMonth);
        Assert.Equal(163m, series.At(Day(2026, 7, 31)));
        Assert.Equal(164m, series.At(Day(2026, 12, 25)));
        // A month without a value between two: the month before. Before the first month: no value.
        Assert.Equal(163m, series.At(Day(2026, 8, 15)));
        Assert.Equal(160m, series.At(Day(2026, 6, 30)));
        Assert.Null(series.At(Day(2025, 8, 31)));
        // 164 / 160 - 1 = 2.5%.
        Assert.Equal(2.5m, series.AnnualRate(Day(2026, 9, 1)));
        Assert.Null(series.AnnualRate(Day(2026, 7, 1)));
        Assert.Null(new PriceIndexSeries([]).LastMonth);
    }
}
