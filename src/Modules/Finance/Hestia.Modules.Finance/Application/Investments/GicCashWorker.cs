using Hestia.Modules.Finance.Application.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary><c>Finance:GicCash</c>: when the rows of the GICs (<see cref="GicCash"/>) catch up with the days.</summary>
public sealed class GicCashOptions
{
    public const string SectionName = "Finance:GicCash";

    /// <summary>After the host starts, the first run waits this long (the migrations and the seeds run first).</summary>
    public TimeSpan FirstDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The time between runs: a payment of a GIC gets its row within this time of its day.</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// Adds the rows of the GIC payments whose day has come (<see cref="GicCash"/>): a GIC changes rarely, but its interest
/// payments and its maturity come with the days. A change to a GIC and an import sync at once; this run is for the days.
/// </summary>
public sealed class GicCashWorker(IServiceScopeFactory scopes, IOptions<GicCashOptions> options, TimeProvider timeProvider,
    ILogger<GicCashWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(options.Value.FirstDelay, timeProvider, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunAsync(stoppingToken);
                await Task.Delay(options.Value.Interval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var changes = scope.ServiceProvider.GetRequiredService<FinanceChanges>();
            var cash = scope.ServiceProvider.GetRequiredService<GicCash>();
            await changes.RunAsync(ChangeEffect.Spending, ct => cash.SyncAsync(cancellationToken: ct), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "GIC cash: the run failed. It runs again in {Interval}", options.Value.Interval);
        }
    }
}
