using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>The CPI by month, to read the index of a day.</summary>
public sealed class PriceIndexSeries
{
    private readonly SortedList<DateOnly, decimal> _months;

    public PriceIndexSeries(IEnumerable<PriceIndex> months)
    {
        _months = new SortedList<DateOnly, decimal>(months.ToDictionary(m => m.Month, m => m.Value));
    }

    /// <summary>The last month with a value; null without values.</summary>
    public DateOnly? LastMonth => _months.Count == 0 ? null : _months.Keys[^1];

    /// <summary>
    /// The index of the month of <paramref name="day"/>. After the last month: the last value (the CPI of a month comes
    /// out some weeks after it). Before the first month, or in a month without a value between two: null.
    /// </summary>
    public decimal? At(DateOnly day)
    {
        var month = new DateOnly(day.Year, day.Month, 1);
        if (_months.TryGetValue(month, out var value))
        {
            return value;
        }
        return LastMonth is { } last && month > last ? _months.Values[^1] : null;
    }

    /// <summary>The inflation of the 12 months to <paramref name="month"/> in percent, with 1 decimal like Statistics Canada; null without both values.</summary>
    public decimal? AnnualRate(DateOnly month) =>
        _months.TryGetValue(month, out var now) && _months.TryGetValue(month.AddYears(-1), out var before)
            ? decimal.Round(((now / before) - 1m) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
}
