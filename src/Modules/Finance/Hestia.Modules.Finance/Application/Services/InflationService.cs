using Hestia.Modules.Finance.Application.Abstractions;
using Hestia.Modules.Finance.Application.Investments;
using Hestia.Modules.Finance.Application.Reports;
using Hestia.Modules.Finance.Application.Services.Interfaces;
using Hestia.Modules.Finance.Contracts;
using Hestia.Modules.Finance.Domain.Entities;
using Hestia.Platform.Exceptions;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Finance.Application.Services;

public class InflationService(
    IPriceIndexRepository prices,
    IInflationSource source,
    InflationStatus status,
    IOptions<InflationOptions> options,
    ReportingCalendar calendar,
    TimeProvider timeProvider,
    ILogger<InflationService> logger) : IInflationService
{
    public async Task<InflationReport> GetAsync(CancellationToken cancellationToken = default) =>
        Report(await prices.GetAllAsync(cancellationToken));

    public async Task<InflationReport> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await status.Lock.WaitAsync(cancellationToken);
        try
        {
            IReadOnlyList<(DateOnly Month, decimal Value)> months;
            try
            {
                months = await source.GetMonthsAsync(options.Value.From, cancellationToken);
            }
            catch (InflationSourceException exception)
            {
                logger.LogWarning(exception, "Inflation: reading {Source} failed: {Error}", source.Name, exception.Message);
                status.LastError = exception.Message;
                return await GetAsync(cancellationToken);
            }

            var stored = (await prices.GetAllAsync(cancellationToken)).ToDictionary(p => p.Month);
            var changed = 0;
            // The last value of a month wins, if the source sends one twice.
            foreach (var (month, value) in months.GroupBy(m => m.Month).Select(g => g.Last()))
            {
                if (value > MaxValue)
                {
                    continue;
                }
                if (stored.TryGetValue(month, out var row))
                {
                    if (row.Value != value || row.Manual)
                    {
                        (row.Value, row.Manual) = (value, false);
                        changed++;
                    }
                }
                else
                {
                    prices.Add(new PriceIndex { Month = month, Value = value });
                    changed++;
                }
            }
            await prices.SaveChangesAsync(cancellationToken);
            status.LastRefresh = timeProvider.GetUtcNow();
            status.LastError = null;
            logger.LogInformation("Inflation: {Count} months from {Source}, {Changed} new or changed", months.Count, source.Name, changed);
            return await GetAsync(cancellationToken);
        }
        finally
        {
            status.Lock.Release();
        }
    }

    public async Task<PriceIndexMonth> SetAsync(DateOnly month, PriceIndexInputDto input, CancellationToken cancellationToken = default)
    {
        var first = FirstDay(month);
        var thisMonth = FirstDay(DateOnly.FromDateTime(calendar.Today()));
        if (first > thisMonth || first < FirstMonth)
        {
            throw new InvalidInputException("month", $"The month must be from {FirstMonth:yyyy-MM} to this month ({thisMonth:yyyy-MM}).");
        }
        await status.Lock.WaitAsync(cancellationToken);
        try
        {
            var all = await prices.GetAllAsync(cancellationToken);
            var row = all.SingleOrDefault(p => p.Month == first);
            if (row is { Manual: false })
            {
                throw new ConflictException($"The {source.Name} published {first:yyyy-MM}: its value stays.");
            }
            if (row is null)
            {
                row = new PriceIndex { Month = first, Manual = true };
                prices.Add(row);
                all.Add(row);
            }
            row.Value = input.Value!.Value;
            await prices.SaveChangesAsync(cancellationToken);
            return Month(row, new PriceIndexSeries(all));
        }
        finally
        {
            status.Lock.Release();
        }
    }

    public async Task RemoveAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        var first = FirstDay(month);
        await status.Lock.WaitAsync(cancellationToken);
        try
        {
            var row = (await prices.GetAllAsync(cancellationToken)).SingleOrDefault(p => p.Month == first)
                      ?? throw new NotFoundException($"The CPI of {first:yyyy-MM}");
            if (!row.Manual)
            {
                throw new ConflictException($"The value of {first:yyyy-MM} comes from the {source.Name}: it cannot be deleted.");
            }
            prices.Remove(row);
            await prices.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            status.Lock.Release();
        }
    }

    /// <summary>Above the largest value that a month can have: the limit of a value entered by hand.</summary>
    private const decimal MaxValue = 10_000m;

    private static readonly DateOnly FirstMonth = new(1900, 1, 1);

    private static DateOnly FirstDay(DateOnly day) => new(day.Year, day.Month, 1);

    private InflationReport Report(List<PriceIndex> all)
    {
        var series = new PriceIndexSeries(all);
        return new InflationReport
        {
            Source = source.Name,
            Series = source.Series,
            LastMonth = series.LastMonth,
            AnnualRate = series.LastMonth is { } last ? series.AnnualRate(last) : null,
            LastRefresh = status.LastRefresh,
            LastError = status.LastError,
            Months = all.OrderByDescending(p => p.Month).Select(p => Month(p, series)).ToList(),
        };
    }

    private static PriceIndexMonth Month(PriceIndex row, PriceIndexSeries series) =>
        new() { Month = row.Month, Value = row.Value, Manual = row.Manual, AnnualRate = series.AnnualRate(row.Month) };
}
