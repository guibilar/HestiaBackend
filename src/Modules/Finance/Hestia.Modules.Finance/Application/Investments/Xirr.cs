namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>
/// The internal rate of return of amounts on days (XIRR): the annual rate r with which the sum of each amount x
/// (1 + r)^-(days since the first day / 365) is zero. Money in is negative, money out is positive.
/// </summary>
public static class Xirr
{
    private const double DaysInYear = 365d;
    private const double Lowest = -0.999999d;
    private const double Highest = 1_000d;

    /// <summary>
    /// The rate in percent, rounded to 2 decimals. Null when there is no such rate: the amounts are all of one sign, or
    /// all on one day.
    /// </summary>
    public static decimal? Rate(IEnumerable<(DateOnly Date, decimal Amount)> amounts) =>
        Solve(amounts) is { } rate ? Percent(rate) : null;

    /// <summary>The rate as a fraction (0.05 is 5%), not rounded; null like <see cref="Rate"/>.</summary>
    public static double? Solve(IEnumerable<(DateOnly Date, decimal Amount)> amounts)
    {
        var flows = amounts.GroupBy(a => a.Date).Select(g => (g.Key, Amount: (double)g.Sum(a => a.Amount)))
            .Where(f => f.Amount != 0d).OrderBy(f => f.Key).ToList();
        if (flows.Count < 2 || !flows.Any(f => f.Amount < 0d) || !flows.Any(f => f.Amount > 0d))
        {
            return null;
        }
        var first = flows[0].Key.DayNumber;
        var years = flows.Select(f => (Years: (f.Key.DayNumber - first) / DaysInYear, f.Amount)).ToList();
        double Value(double rate) => years.Sum(f => f.Amount * Math.Pow(1d + rate, -f.Years));

        // Bisection: slow but sure, and 200 halvings are far below a cent.
        var (low, high) = (Lowest, Highest);
        var (valueLow, valueHigh) = (Value(low), Value(high));
        if (double.IsNaN(valueLow) || double.IsNaN(valueHigh) || Math.Sign(valueLow) == Math.Sign(valueHigh))
        {
            return null;
        }
        for (var i = 0; i < 200 && high - low > 1e-12; i++)
        {
            var middle = (low + high) / 2d;
            var value = Value(middle);
            if (Math.Sign(value) == Math.Sign(valueLow))
            {
                (low, valueLow) = (middle, value);
            }
            else
            {
                high = middle;
            }
        }
        return (low + high) / 2d;
    }

    /// <summary>A rate as a fraction (0.05) in percent with 2 decimals (5.00).</summary>
    public static decimal Percent(double rate) => decimal.Round((decimal)(rate * 100d), 2, MidpointRounding.AwayFromZero);
}
