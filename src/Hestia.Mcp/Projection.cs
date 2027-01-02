using ModelContextProtocol;

namespace Hestia.Mcp;

/// <summary>One year of a projection, in cents: what was paid in until its end, what the year earned, and the balance.</summary>
public sealed record ProjectedYear(int Year, decimal PaidIn, decimal Growth, decimal Balance);

/// <summary>
/// What an amount grows to at a constant rate, with the same amount added at the end of each month. It calculates with
/// decimal numbers month by month, and rounds only the results: <see cref="FinalAmount"/> is always
/// <see cref="PaidIn"/> plus <see cref="Growth"/>.
/// </summary>
public sealed record Projection(
    decimal FinalAmount, decimal PaidIn, decimal Growth, decimal? InTodaysMoney, IReadOnlyList<ProjectedYear> Years)
{
    public const int MaxYears = 100;
    private const decimal MaxAmount = 1_000_000_000_000m;

    /// <param name="start">The amount at the start.</param>
    /// <param name="ratePercent">The yearly rate, for example 5 for 5%.</param>
    /// <param name="months">How long.</param>
    /// <param name="monthly">What is added at the end of each month.</param>
    /// <param name="compoundsPerYear">1, 2, 4, or 12. With 1, the rate is what one full year gives.</param>
    /// <param name="inflationPercent">The yearly inflation, for the value in today's money.</param>
    public static Projection Of(
        decimal start, decimal ratePercent, int months, decimal monthly, int compoundsPerYear, decimal? inflationPercent)
    {
        Check(start is >= 0 and <= MaxAmount, "start_amount must be 0 or more.");
        Check(monthly is >= 0 and <= MaxAmount, "monthly_contribution must be 0 or more.");
        Check(ratePercent is > -100 and <= 100, "annual_return_percent must be more than -100 and at most 100. Write 5 for 5%.");
        Check(inflationPercent is null or (> -100 and <= 100), "inflation_percent must be more than -100 and at most 100. Write 2 for 2%.");
        Check(months is >= 1 and <= MaxYears * 12, $"The time must be from 1 month to {MaxYears} years.");

        try
        {
            var factor = Root(1m + (ratePercent / 100m / compoundsPerYear), 12 / compoundsPerYear);
            var balance = start;
            var years = new List<ProjectedYear>();
            var (paidBefore, balanceBefore) = (Cents(start), Cents(start));
            for (var month = 1; month <= months; month++)
            {
                balance = (balance * factor) + monthly;
                if (month % 12 == 0 || month == months)
                {
                    var (paid, rounded) = (Cents(start + (monthly * month)), Cents(balance));
                    years.Add(new ProjectedYear((month + 11) / 12, paid, rounded - balanceBefore - (paid - paidBefore), rounded));
                    (paidBefore, balanceBefore) = (paid, rounded);
                }
            }
            decimal? real = inflationPercent is { } inflation
                ? Cents(balance / Expression.Power(Root(1m + (inflation / 100m), 12), months))
                : null;
            return new Projection(balanceBefore, paidBefore, balanceBefore - paidBefore, real, years);
        }
        catch (Exception exception) when (exception is OverflowException or DivideByZeroException)
        {
            throw new McpException("The result is too large. Use a smaller rate, amount, or time.");
        }
    }

    /// <summary>The root of a positive number: a first value with binary numbers, then exact to the last digits (Newton).</summary>
    private static decimal Root(decimal value, int degree)
    {
        if (degree == 1)
        {
            return value;
        }
        var root = (decimal)Math.Pow((double)value, 1d / degree);
        for (var step = 0; step < 2; step++)
        {
            root -= (Expression.Power(root, degree) - value) / (degree * Expression.Power(root, degree - 1));
        }
        return root;
    }

    private static decimal Cents(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero) + 0.00m;

    private static void Check(bool valid, string message)
    {
        if (!valid)
        {
            throw new McpException(message);
        }
    }
}
