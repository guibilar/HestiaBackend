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
    /// The index of the month of <paramref name="day"/>. A month without a value has the value of the last month before
    /// it: after the last month, because the CPI of a month comes out some weeks after it; between two months, because
    /// a month entered by hand can be ahead of the bank. Before the first month: null.
    /// </summary>
    public decimal? At(DateOnly day)
    {
        var month = new DateOnly(day.Year, day.Month, 1);
        if (_months.TryGetValue(month, out var value))
        {
            return value;
        }
        // The last month before: a binary search in the sorted months.
        var (low, high) = (0, _months.Count - 1);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            if (_months.Keys[middle] < month)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return high >= 0 ? _months.Values[high] : null;
    }

    /// <summary>The inflation of the 12 months to <paramref name="month"/> in percent, with 1 decimal like Statistics Canada; null without both values.</summary>
    public decimal? AnnualRate(DateOnly month) =>
        _months.TryGetValue(month, out var now) && _months.TryGetValue(month.AddYears(-1), out var before)
            ? decimal.Round(((now / before) - 1m) * 100m, 1, MidpointRounding.AwayFromZero)
            : null;
}
