using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Tests;

/// <summary>The interest rules of a GIC: each expected amount is worked out by hand in the comment.</summary>
public class GicCalculatorTests
{
    private static DateOnly Day(int year, int month, int day) => new(year, month, day);

    [Fact]
    public void Simple_CountsTheDaysOver365()
    {
        var terms = new GicTerms(10_000m, 5m, Day(2026, 1, 1), Day(2027, 1, 1), GicInterest.Simple);

        // 182 days: 10,000 x 5% x 182 / 365 = 249.315.
        var half = GicCalculator.Calculate(terms, Day(2026, 7, 2));

        Assert.Equal((GicStatus.Active, 365, 183), (half.Status, half.TermDays, half.DaysToMaturity));
        Assert.Equal((10_249.32m, 249.32m, 0m), (half.Value, half.InterestEarned, half.InterestPaidOut));
        // 365 days: 500.
        Assert.Equal((10_500m, 500m, 5m), (half.MaturityValue, half.TotalInterest, half.AnnualYield));
    }

    [Fact]
    public void ALeapYear_GivesSimpleInterestOneDayMore()
    {
        // 366 days: 10,000 x 5% x 366 / 365 = 501.3699.
        var amounts = GicCalculator.Calculate(new GicTerms(10_000m, 5m, Day(2028, 1, 1), Day(2029, 1, 1), GicInterest.Simple), Day(2028, 1, 1));

        Assert.Equal(501.37m, amounts.TotalInterest);
    }

    [Fact]
    public void CompoundAnnually_AddsTheInterestEachYear_AndIsSimpleInsideAYear()
    {
        var terms = new GicTerms(10_000m, 5m, Day(2026, 1, 1), Day(2029, 1, 1), GicInterest.CompoundAnnually);

        // After one year: 10,500. Then 182 days: 10,500 x 5% x 182 / 365 = 261.7808.
        var amounts = GicCalculator.Calculate(terms, Day(2027, 7, 2));

        Assert.Equal((10_761.78m, 761.78m), (amounts.Value, amounts.InterestEarned));
        // 10,000 x 1.05^3 = 11,576.25.
        Assert.Equal((11_576.25m, 1_576.25m, 5m), (amounts.MaturityValue, amounts.TotalInterest, amounts.AnnualYield));
    }

    [Fact]
    public void CompoundingMoreOften_GivesAHigherYield()
    {
        var start = Day(2026, 1, 1);
        var end = Day(2027, 1, 1);

        // 10,000 x 1.03^2 = 10,609.00; yield 6.09%.
        var semi = GicCalculator.Calculate(new GicTerms(10_000m, 6m, start, end, GicInterest.CompoundSemiAnnually), start);
        // 10,000 x 1.005^12 = 10,616.778; yield 6.168%.
        var monthly = GicCalculator.Calculate(new GicTerms(10_000m, 6m, start, end, GicInterest.CompoundMonthly), start);

        Assert.Equal((10_609.00m, 6.09m), (semi.MaturityValue, semi.AnnualYield));
        Assert.Equal((10_616.78m, 6.168m), (monthly.MaturityValue, monthly.AnnualYield));
    }

    [Fact]
    public void PaidMonthly_KeepsThePrincipal_AndPaysTheLastMonthAtMaturity()
    {
        var terms = new GicTerms(12_000m, 6m, Day(2026, 1, 15), Day(2027, 1, 15), GicInterest.PaidMonthly);

        // Three payments of 60 (Feb 15, Mar 15, Apr 15), then 15 days: 12,000 x 6% x 15 / 365 = 29.589.
        var amounts = GicCalculator.Calculate(terms, Day(2026, 4, 30));

        Assert.Equal((12_029.59m, 209.59m, 180m), (amounts.Value, amounts.InterestEarned, amounts.InterestPaidOut));
        // Twelve payments of 60; the twelfth comes with the principal.
        Assert.Equal((12_060m, 720m, 6m), (amounts.MaturityValue, amounts.TotalInterest, amounts.AnnualYield));
    }

    [Fact]
    public void PaidAnnually_WithAShorterLastPeriod_PaysItsInterestAtMaturity()
    {
        var terms = new GicTerms(10_000m, 4m, Day(2026, 1, 1), Day(2027, 7, 1), GicInterest.PaidAnnually);

        var amounts = GicCalculator.Calculate(terms, Day(2027, 7, 1));

        // One payment of 400 on 2027-01-01, then 181 days: 10,000 x 4% x 181 / 365 = 198.356.
        Assert.Equal((GicStatus.Matured, 0), (amounts.Status, amounts.DaysToMaturity));
        Assert.Equal((10_198.36m, 598.36m, 400m), (amounts.MaturityValue, amounts.TotalInterest, amounts.InterestPaidOut));
        Assert.Equal(amounts.MaturityValue, amounts.Value);
    }

    [Fact]
    public void BeforeTheStart_ThereIsNoInterest_AndAfterTheMaturity_NoMore()
    {
        var terms = new GicTerms(5_000m, 4m, Day(2026, 6, 1), Day(2027, 6, 1), GicInterest.CompoundAnnually);

        var before = GicCalculator.Calculate(terms, Day(2026, 5, 1));
        var after = GicCalculator.Calculate(terms, Day(2030, 1, 1));

        Assert.Equal((GicStatus.Upcoming, 5_000m, 0m, 365), (before.Status, before.Value, before.InterestEarned, before.DaysToMaturity));
        Assert.Equal((GicStatus.Matured, 5_200m, 200m, 0), (after.Status, after.Value, after.InterestEarned, after.DaysToMaturity));
    }

    [Fact]
    public void AZeroRate_EarnsNothing()
    {
        var amounts = GicCalculator.Calculate(new GicTerms(1_000m, 0m, Day(2026, 1, 1), Day(2031, 1, 1), GicInterest.CompoundMonthly), Day(2028, 1, 1));

        Assert.Equal((1_000m, 1_000m, 0m, 0m), (amounts.Value, amounts.MaturityValue, amounts.TotalInterest, amounts.AnnualYield));
    }
}
