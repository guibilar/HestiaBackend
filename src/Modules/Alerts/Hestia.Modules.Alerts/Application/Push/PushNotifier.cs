using Hestia.Modules.Alerts.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Alerts.Application.Push;

/// <summary>What one pass of the notifier did.</summary>
public sealed record PushResult(int Sent, int Failed);

/// <summary>
/// Sends a push notification for each new alert (<see cref="PushOptions"/>): open, raised in the last
/// <see cref="PushOptions.MaxAge"/>, at least <see cref="PushOptions.MinSeverity"/>, not sent yet, and not dismissed. A sent alert gets
/// <c>NotifiedAt</c>, so it is sent once. A failed send is tried again at the next pass. An alert that becomes more
/// severe later is sent then (when it was below the limit before).
/// </summary>
public sealed class PushNotifier(
    IServiceScopeFactory scopes,
    IOptionsMonitor<PushOptions> options,
    TimeProvider time,
    ILogger<PushNotifier> logger)
{
    /// <summary>The most notifications in one pass: a burst after an outage stays small.</summary>
    public const int MaxPerPass = 20;

    public async Task<PushResult> SendPendingAsync(CancellationToken cancellationToken)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            return new PushResult(0, 0);
        }
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<IPushSender>();
        var now = time.GetUtcNow();
        var cutoff = now - settings.MaxAge;
        var severities = settings.SentSeverities.ToList();
        var pending = await db.Alerts
            .Where(a => a.NotifiedAt == null && a.ResolvedAt == null && a.DismissedAt == null && a.RaisedAt >= cutoff && severities.Contains(a.Severity))
            .OrderBy(a => a.RaisedAt).ThenBy(a => a.Id)
            .Take(MaxPerPass)
            .ToListAsync(cancellationToken);

        int sent = 0, failed = 0;
        foreach (var alert in pending)
        {
            var text = AlertText.Render(alert.Text, AlertValuesJson.Read(alert.Values), settings.ShowAmounts);
            var link = string.IsNullOrWhiteSpace(settings.AppUrl) || string.IsNullOrWhiteSpace(alert.Link)
                ? null
                : settings.AppUrl.TrimEnd('/') + "/" + alert.Link.TrimStart('/');
            try
            {
                await sender.SendAsync(new PushMessage(alert.Title, text, alert.Severity, link), cancellationToken);
                alert.NotifiedAt = now;
                sent++;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                failed++;
                logger.LogWarning("Alerts: the push notification of {Key} failed; it is tried again in {Interval}: {Error}",
                    alert.Key, settings.Interval, exception.Message);
                // The server is down or refuses: the rest waits for the next pass.
                break;
            }
        }
        if (sent > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Alerts: sent {Count} push notification(s)", sent);
        }
        return new PushResult(sent, failed);
    }
}

/// <summary>Runs the <see cref="PushNotifier"/> every <see cref="PushOptions.Interval"/> while push is on.</summary>
public sealed class PushWorker(PushNotifier notifier, IOptionsMonitor<PushOptions> options, ILogger<PushWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await notifier.SendPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Alerts: the push notifications failed");
            }
            try
            {
                await Task.Delay(options.CurrentValue.Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
