using Hestia.Modules.Finance.Application.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Finance.Application.Investments;

/// <summary>Reads the CPI from its source each day (<see cref="InflationOptions"/>), and sooner again after a failure.</summary>
public sealed class InflationWorker(IServiceScopeFactory scopes, IOptions<InflationOptions> options, TimeProvider timeProvider,
    ILogger<InflationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }
        try
        {
            await Task.Delay(options.Value.FirstDelay, timeProvider, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var worked = await RunAsync(stoppingToken);
                await Task.Delay(worked ? options.Value.Interval : options.Value.RetryDelay, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }

    /// <summary>One read. True when it worked.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var report = await scope.ServiceProvider.GetRequiredService<IInflationService>().RefreshAsync(cancellationToken);
            return report.LastError is null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Inflation: the read failed. It runs again in {Delay}", options.Value.RetryDelay);
            return false;
        }
    }
}
