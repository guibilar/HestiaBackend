using Hestia.Modules.Finance.Contracts;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>The fixed terms of a GIC: all that its amounts depend on.</summary>
public readonly record struct GicTerms(decimal Principal, decimal Rate, DateOnly StartDate, DateOnly MaturityDate, GicInterest Interest)
{
    /// <summary>
    /// The terms of a stored GIC. A GIC that was cashed early ends on the day it was cashed: the interest of the last,
    /// shorter period comes with the principal on that day.
    /// </summary>
    public static GicTerms Of(Domain.Entities.Gic gic) =>
        new(gic.Principal, gic.Rate, gic.StartDate, gic.CashedOn ?? gic.MaturityDate, gic.Interest);
}

/// <summary>The amounts of a GIC on a day, in cents.</summary>
public readonly record struct GicAmounts(
    GicStatus Status,
    int TermDays,
    int DaysToMaturity,
    decimal Value,
    decimal InterestEarned,
    decimal InterestPaidOut,
    decimal MaturityValue,
    decimal TotalInterest,
    decimal AnnualYield);

/// <summary>One payment of the issuer of a GIC.</summary>
/// <param name="Amount">In cents. At maturity: the principal and the interest that was not paid before.</param>
/// <param name="AtMaturity">True for the payment of the maturity date; false for the interest of a period.</param>
public readonly record struct GicPayment(DateOnly Date, decimal Amount, bool AtMaturity);

/// <summary>
/// The interest rules of a GIC. The rate is the annual rate; a part of a year counts by its days over 365.
/// <list type="bullet">
/// <item><b>Simple</b>: principal x rate x days / 365.</item>
/// <item><b>Compound</b>: at the end of each period (a year, six months, a month, counted from the start date) the
/// interest of the period joins the value. Inside a period, the interest is simple on the value at its start, at most
/// the interest of the whole period.</item>
/// <item><b>Paid out</b>: at the end of each period the issuer pays principal x rate / periods per year. The value is
/// the principal and the simple interest since the last payment. The interest of a last, shorter period is paid at maturity.</item>
/// </list>
/// From the maturity date on, the GIC is paid out: its amounts stay the ones of the maturity date.
/// </summary>
public static class GicCalculator
{
    private const decimal DaysInYear = 365m;

    public static GicAmounts Calculate(GicTerms terms, DateOnly day)
    {
        var termDays = terms.MaturityDate.DayNumber - terms.StartDate.DayNumber;
        var status = day < terms.StartDate ? GicStatus.Upcoming : day >= terms.MaturityDate ? GicStatus.Matured : GicStatus.Active;
        // Before the start there is no interest; after the maturity there is no more.
        var at = day < terms.StartDate ? terms.StartDate : day > terms.MaturityDate ? terms.MaturityDate : day;

        var (earned, paidOut) = InterestTo(terms, at, atMaturity: at == terms.MaturityDate);
        var (total, totalPaidBefore) = InterestTo(terms, terms.MaturityDate, atMaturity: true);
        // Each amount is rounded once, and the values are made of the rounded amounts: so they always add up.
        return new GicAmounts(
            status,
            termDays,
            // From the day itself, also before the start: "in 6 months" is from today, not the length of the term.
            status == GicStatus.Matured ? 0 : terms.MaturityDate.DayNumber - day.DayNumber,
            terms.Principal + Cents(earned) - Cents(paidOut),
            Cents(earned),
            Cents(paidOut),
            terms.Principal + Cents(total) - Cents(totalPaidBefore),
            Cents(total),
            decimal.Round(AnnualYield(terms), 3, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// All that the issuer pays, oldest first: the interest of each period of a paid-out GIC (not a payment of nothing,
    /// at a rate of zero), then the payment of the maturity date. Their sum is the principal and the total interest.
    /// </summary>
    public static IReadOnlyList<GicPayment> Payments(GicTerms terms)
    {
        var payments = new List<GicPayment>();
        if (IsPaidOut(terms.Interest))
        {
            var periods = PeriodsPerYear(terms.Interest);
            var months = 12 / periods;
            var perPeriod = terms.Principal * (terms.Rate / 100m) / periods;
            var paid = 0m;
            // The payment that falls on the maturity date comes with the principal.
            for (var period = 1; terms.StartDate.AddMonths(months * period) < terms.MaturityDate; period++)
            {
                // The rounded total up to this period, less what was paid: so the payments add up to the amounts of Calculate.
                var total = Cents(perPeriod * period);
                if (total > paid)
                {
                    payments.Add(new GicPayment(terms.StartDate.AddMonths(months * period), total - paid, AtMaturity: false));
                }
                paid = total;
            }
        }
        payments.Add(new GicPayment(terms.MaturityDate, Calculate(terms, terms.MaturityDate).MaturityValue, AtMaturity: true));
        return payments;
    }

    /// <summary>
    /// The interest of the GIC that is income of <paramref name="year"/> under the Canadian rules (the Income Tax Act,
    /// s. 12(3) and 12(4)). Interest that is paid out is income of the year it is paid. Interest that is not paid out is
    /// income on each anniversary of the start (annual accrual), even though it comes at maturity; the rest comes on
    /// the maturity date. Over all years the amounts add up to the total interest.
    /// </summary>
    public static decimal TaxableInterest(GicTerms terms, int year)
    {
        if (IsPaidOut(terms.Interest))
        {
            return Payments(terms)
                .Where(payment => payment.Date.Year == year)
                .Sum(payment => payment.AtMaturity ? payment.Amount - terms.Principal : payment.Amount);
        }
        var taxable = 0m;
        var before = 0m;
        foreach (var day in AccrualDays(terms))
        {
            var earned = Calculate(terms, day).InterestEarned;
            if (day.Year == year)
            {
                taxable += earned - before;
            }
            before = earned;
        }
        return taxable;
    }

    /// <summary>Each anniversary of the start before the maturity, then the maturity date.</summary>
    private static IEnumerable<DateOnly> AccrualDays(GicTerms terms)
    {
        for (var years = 1; terms.StartDate.AddYears(years) < terms.MaturityDate; years++)
        {
            yield return terms.StartDate.AddYears(years);
        }
        yield return terms.MaturityDate;
    }

    /// <summary>
    /// The interest earned from the start to <paramref name="day"/>, and the part of it that was paid out before that
    /// day. At maturity, the payment of the maturity date itself is not "before": it comes with the principal.
    /// </summary>
    private static (decimal Earned, decimal PaidOut) InterestTo(GicTerms terms, DateOnly day, bool atMaturity)
    {
        var rate = terms.Rate / 100m;
        var periods = PeriodsPerYear(terms.Interest);
        if (periods == 0)
        {
            return (terms.Principal * rate * (day.DayNumber - terms.StartDate.DayNumber) / DaysInYear, 0m);
        }

        // The periods that ended on or before the day, and the start of the one the day is in.
        var months = 12 / periods;
        var complete = 0;
        while (terms.StartDate.AddMonths(months * (complete + 1)) <= day)
        {
            complete++;
        }
        var periodStart = terms.StartDate.AddMonths(months * complete);
        // A half year of 184 days is more than half of 365: without the limit, the interest of the last days of
        // a period would be more than the interest of the whole period, and the value would fall when it ends.
        var partOfYear = Math.Min((day.DayNumber - periodStart.DayNumber) / DaysInYear, 1m / periods);

        if (IsPaidOut(terms.Interest))
        {
            var perPeriod = terms.Principal * rate / periods;
            var earned = (perPeriod * complete) + (terms.Principal * rate * partOfYear);
            // The payment that falls on the maturity date comes with the principal.
            var paid = atMaturity && periodStart == day && complete > 0 ? complete - 1 : complete;
            return (earned, perPeriod * paid);
        }

        var value = terms.Principal * Power(1m + (rate / periods), complete);
        value += value * rate * partOfYear;
        return (value - terms.Principal, 0m);
    }

    /// <summary>The effective annual yield in percent: above the rate only when the interest compounds more than once a year.</summary>
    private static decimal AnnualYield(GicTerms terms)
    {
        var periods = PeriodsPerYear(terms.Interest);
        return periods <= 1 || IsPaidOut(terms.Interest)
            ? terms.Rate
            : (Power(1m + (terms.Rate / 100m / periods), periods) - 1m) * 100m;
    }

    private static int PeriodsPerYear(GicInterest interest) => interest switch
    {
        GicInterest.Simple => 0,
        GicInterest.CompoundAnnually or GicInterest.PaidAnnually => 1,
        GicInterest.CompoundSemiAnnually => 2,
        GicInterest.CompoundMonthly or GicInterest.PaidMonthly => 12,
        _ => throw new ArgumentOutOfRangeException(nameof(interest), interest, null),
    };

    private static bool IsPaidOut(GicInterest interest) => interest is GicInterest.PaidMonthly or GicInterest.PaidAnnually;

    // Exact decimal arithmetic: at most 120 factors (10 years of months).
    private static decimal Power(decimal value, int exponent)
    {
        var result = 1m;
        for (var i = 0; i < exponent; i++)
        {
            result *= value;
        }
        return result;
    }

    private static decimal Cents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
