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

        // May 1 to June 1 of the next year: the 31 days to the start and the 365 of the term.
        Assert.Equal((GicStatus.Upcoming, 5_000m, 0m, 396, 365), (before.Status, before.Value, before.InterestEarned, before.DaysToMaturity, before.TermDays));
        Assert.Equal((GicStatus.Matured, 5_200m, 200m, 0), (after.Status, after.Value, after.InterestEarned, after.DaysToMaturity));
    }

    [Fact]
    public void AZeroRate_EarnsNothing()
    {
        var amounts = GicCalculator.Calculate(new GicTerms(1_000m, 0m, Day(2026, 1, 1), Day(2031, 1, 1), GicInterest.CompoundMonthly), Day(2028, 1, 1));

        Assert.Equal((1_000m, 1_000m, 0m, 0m), (amounts.Value, amounts.MaturityValue, amounts.TotalInterest, amounts.AnnualYield));
    }

    /// <summary>Many terms, day by day: what must hold for every GIC, whatever its rule.</summary>
    [Fact]
    public void OnEveryDayOfManyTerms_TheAmountsAreConsistent()
    {
        var random = new Random(20261213);
        var problems = new List<string>();
        for (var i = 0; i < 400; i++)
        {
            var start = new DateOnly(2019, 1, 1).AddDays(random.Next(0, 3000));
            var maturity = start.AddDays(random.Next(1, 3650));
            var interest = Enum.GetValues<GicInterest>()[random.Next(6)];
            var terms = new GicTerms(random.Next(1, 5_000_000) / 100m, random.Next(0, 30_001) / 1000m, start, maturity, interest);
            var atMaturity = GicCalculator.Calculate(terms, maturity);
            var previous = GicCalculator.Calculate(terms, start);
            if (previous.Value != terms.Principal || previous.InterestEarned != 0m)
            {
                problems.Add($"{terms}: starts at {previous.Value}");
            }
            for (var day = start.AddDays(1); day <= maturity; day = day.AddDays(1))
            {
                var now = GicCalculator.Calculate(terms, day);
                if (now.InterestEarned < previous.InterestEarned)
                {
                    problems.Add($"{terms}: earned falls on {day}: {previous.InterestEarned} -> {now.InterestEarned}");
                    break;
                }
                if (now.InterestPaidOut < previous.InterestPaidOut || now.Value < terms.Principal || now.Value != terms.Principal + now.InterestEarned - now.InterestPaidOut)
                {
                    problems.Add($"{terms}: {day}: value {now.Value}, earned {now.InterestEarned}, paid {now.InterestPaidOut}");
                    break;
                }
                previous = now;
            }
            // The payments: in order, none of nothing, the last at maturity, and their sum is all that the GIC gives.
            var payments = GicCalculator.Payments(terms);
            if (payments.Sum(p => p.Amount) != terms.Principal + atMaturity.TotalInterest
                || payments[^1] != new GicPayment(maturity, atMaturity.MaturityValue, true)
                || payments.Take(payments.Count - 1).Any(p => p.AtMaturity || p.Amount <= 0m || p.Date <= start || p.Date >= maturity)
                || !payments.Select(p => p.Date).SequenceEqual(payments.Select(p => p.Date).Distinct().Order()))
            {
                problems.Add($"{terms}: payments {string.Join(", ", payments.Take(5))}");
            }
            // On a day, the interest that was paid out is the sum of the payments up to that day.
            var check = start.AddDays(random.Next(0, maturity.DayNumber - start.DayNumber));
            var paidByThen = payments.Where(p => !p.AtMaturity && p.Date <= check).Sum(p => p.Amount);
            if (GicCalculator.Calculate(terms, check).InterestPaidOut != paidByThen)
            {
                problems.Add($"{terms}: paid out by {check}: {GicCalculator.Calculate(terms, check).InterestPaidOut}, payments {paidByThen}");
            }
            // The income of each year (the Canadian rules) adds up to all the interest, from the start year to the maturity year.
            var byYear = Enumerable.Range(start.Year, maturity.Year - start.Year + 1).Sum(year => GicCalculator.TaxableInterest(terms, year));
            if (byYear != atMaturity.TotalInterest || GicCalculator.TaxableInterest(terms, start.Year - 1) != 0m
                || GicCalculator.TaxableInterest(terms, maturity.Year + 1) != 0m)
            {
                problems.Add($"{terms}: income by year {byYear}, total interest {atMaturity.TotalInterest}");
            }
            if (atMaturity.Value != atMaturity.MaturityValue || atMaturity.InterestEarned != atMaturity.TotalInterest
                || GicCalculator.Calculate(terms, maturity.AddDays(400)) with { Status = atMaturity.Status } != atMaturity)
            {
                problems.Add($"{terms}: at maturity {atMaturity}");
            }
        }
        Assert.True(problems.Count == 0, $"{problems.Count} problems, for example:\n{string.Join("\n", problems.Take(8))}");
    }

    [Fact]
    public void Payments_AreTheInterestOfEachPeriod_ThenThePrincipalWithTheLastInterest()
    {
        // 12,000 at 5%, paid monthly for six months: 50 a month, and the sixth comes with the principal.
        var monthly = GicCalculator.Payments(new GicTerms(12_000m, 5m, new DateOnly(2026, 1, 15), new DateOnly(2026, 7, 15), GicInterest.PaidMonthly));
        Assert.Equal(
        [
            new GicPayment(new DateOnly(2026, 2, 15), 50m, false),
            new GicPayment(new DateOnly(2026, 3, 15), 50m, false),
            new GicPayment(new DateOnly(2026, 4, 15), 50m, false),
            new GicPayment(new DateOnly(2026, 5, 15), 50m, false),
            new GicPayment(new DateOnly(2026, 6, 15), 50m, false),
            new GicPayment(new DateOnly(2026, 7, 15), 12_050m, true),
        ], monthly);

        // A GIC that keeps its interest pays once.
        var compound = GicCalculator.Payments(new GicTerms(10_000m, 5m, new DateOnly(2026, 1, 1), new DateOnly(2029, 1, 1), GicInterest.CompoundAnnually));
        Assert.Equal([new GicPayment(new DateOnly(2029, 1, 1), 11_576.25m, true)], compound);

        // 1,000 at 1% a month is 0.8333...: the cents add up to the total, 0.83 or 0.84 each.
        var cents = GicCalculator.Payments(new GicTerms(1_000m, 1m, new DateOnly(2026, 1, 31), new DateOnly(2027, 1, 31), GicInterest.PaidMonthly));
        Assert.Equal(12, cents.Count);
        Assert.Equal(1_010m, cents.Sum(p => p.Amount));
        Assert.All(cents.Take(11), p => Assert.InRange(p.Amount, 0.83m, 0.84m));
        // A start on the 31st: the payments are on the last day of a shorter month.
        Assert.Equal(new DateOnly(2026, 2, 28), cents[0].Date);

        // At a rate of zero there is no interest payment: only the principal comes back.
        Assert.Single(GicCalculator.Payments(new GicTerms(500m, 0m, new DateOnly(2026, 1, 1), new DateOnly(2027, 1, 1), GicInterest.PaidMonthly)));
    }

    [Fact]
    public void TaxableInterest_AccruesOnEachAnniversary_OrWhenPaid()
    {
        // 10,000 at 5% compounded yearly from July 1st, 2026, for three years: income on each anniversary, none in 2026.
        var compound = new GicTerms(10_000m, 5m, new DateOnly(2026, 7, 1), new DateOnly(2029, 7, 1), GicInterest.CompoundAnnually);
        Assert.Equal([0m, 500m, 525m, 551.25m, 0m],
            Enumerable.Range(2026, 5).Select(year => GicCalculator.TaxableInterest(compound, year)));

        // Simple interest for 18 months: one year on the anniversary, the last 184 days at maturity.
        var simple = new GicTerms(10_000m, 4m, new DateOnly(2025, 7, 1), new DateOnly(2027, 1, 1), GicInterest.Simple);
        Assert.Equal([0m, 400m, 201.64m], Enumerable.Range(2025, 3).Select(year => GicCalculator.TaxableInterest(simple, year)));
        // Both days in one calendar year: all the interest is income of that year.
        var sameYear = new GicTerms(10_000m, 4m, new DateOnly(2026, 1, 1), new DateOnly(2027, 7, 1), GicInterest.Simple);
        Assert.Equal((0m, 598.36m), (GicCalculator.TaxableInterest(sameYear, 2026), GicCalculator.TaxableInterest(sameYear, 2027)));

        // Paid monthly: income when paid, so the payments of each calendar year.
        var monthly = new GicTerms(12_000m, 5m, new DateOnly(2026, 10, 15), new DateOnly(2027, 4, 15), GicInterest.PaidMonthly);
        Assert.Equal((100m, 200m), (GicCalculator.TaxableInterest(monthly, 2026), GicCalculator.TaxableInterest(monthly, 2027)));
    }
}
