using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>
/// The returns of GICs (<see cref="GicReturnsReport"/>). The money of a GIC: its principal on the start date (in), each
/// payment of the issuer up to today (out), and for a GIC that is active, what it is worth today (out). The real return
/// is the XIRR of the same amounts in the money of the last day: each amount x CPI of the last day / CPI of its day.
/// </summary>
public static class GicReturns
{
    public static GicReturnsReport Calculate(IReadOnlyList<Gic> gics, DateOnly today, PriceIndexSeries prices)
    {
        var bought = gics.Where(gic => gic.StartDate <= today).ToList();
        var lines = bought.Select(gic =>
        {
            var amounts = Amounts(gic, today);
            var line = new GicReturnLine
            {
                GicId = gic.Id,
                Issuer = gic.Issuer,
                AccountName = gic.Account!.Name,
                Status = GicCalculator.Calculate(Terms(gic), today).Status,
                Principal = gic.Principal,
            };
            Fill(line, amounts, prices);
            return line;
        }).ToList();
        GicReturn? total = null;
        if (bought.Count > 0)
        {
            total = new GicReturn();
            Fill(total, bought.SelectMany(gic => Amounts(gic, today)).ToList(), prices);
        }
        return new GicReturnsReport { AsOf = today, InflationTo = prices.LastMonth, Total = total, Gics = lines };
    }

    private static List<(DateOnly Date, decimal Amount)> Amounts(Gic gic, DateOnly today)
    {
        var terms = Terms(gic);
        var amounts = new List<(DateOnly Date, decimal Amount)> { (gic.StartDate, -gic.Principal) };
        amounts.AddRange(GicCalculator.Payments(terms).Where(p => p.Date <= today).Select(p => (p.Date, p.Amount)));
        if (today < gic.MaturityDate)
        {
            amounts.Add((today, GicCalculator.Calculate(terms, today).Value));
        }
        return amounts;
    }

    private static void Fill(GicReturn result, List<(DateOnly Date, decimal Amount)> amounts, PriceIndexSeries prices)
    {
        result.From = amounts.Min(a => a.Date);
        result.To = amounts.Max(a => a.Date);
        var nominal = Xirr.Solve(amounts);
        result.Nominal = nominal is { } n ? Xirr.Percent(n) : null;
        if (nominal is null || prices.At(result.To) is not { } last)
        {
            return;
        }
        var real = new List<(DateOnly Date, decimal Amount)>();
        foreach (var (date, amount) in amounts)
        {
            if (prices.At(date) is not { } price)
            {
                return;
            }
            real.Add((date, amount * last / price));
        }
        if (Xirr.Solve(real) is { } r)
        {
            result.Real = Xirr.Percent(r);
            // (1 + nominal) = (1 + real) x (1 + inflation).
            result.Inflation = Xirr.Percent(((1d + nominal.Value) / (1d + r)) - 1d);
        }
    }

    private static GicTerms Terms(Gic gic) => new(gic.Principal, gic.Rate, gic.StartDate, gic.MaturityDate, gic.Interest);
}
