using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Alerts.Domain;
using Hestia.Modules.Alerts.Infrastructure;
using Hestia.Platform.Exceptions;
using Hestia.Platform.Hosting;
using Microsoft.EntityFrameworkCore;

namespace Hestia.Modules.Alerts.Application;

/// <summary>
/// Dismisses an alert, and takes that back. A dismissed alert stays open in the store, so a check does not raise it again,
/// but Today, <c>GET /api/alerts</c>, and the push notifications leave it out.
/// </summary>
public sealed class AlertDismissal(AlertsDbContext db, HestiaDays days, AlertsRunner runner)
{
    /// <summary>The values that count things, for example unsorted transactions: one more is news.</summary>
    private const string CountValue = "count";

    public async Task DismissAsync(Guid alertId, CancellationToken cancellationToken)
    {
        var alert = await FindAsync(alertId, cancellationToken);
        alert.DismissedAt ??= days.Now;
        await db.SaveChangesAsync(cancellationToken);
        runner.DismissalChanged();
    }

    /// <summary>"Undo": the alert shows again.</summary>
    public async Task RestoreAsync(Guid alertId, CancellationToken cancellationToken)
    {
        var alert = await FindAsync(alertId, cancellationToken);
        alert.DismissedAt = null;
        await db.SaveChangesAsync(cancellationToken);
        runner.DismissalChanged();
    }

    private async Task<Alert> FindAsync(Guid alertId, CancellationToken cancellationToken) =>
        await db.Alerts.FirstOrDefaultAsync(a => a.Id == alertId, cancellationToken)
        ?? throw new NotFoundException("Alert", alertId);

    /// <summary>
    /// Whether a check found news about a dismissed alert, so it must show again: it is more severe, it counts more things
    /// (one more transaction to sort), or it is about another day (the next renewal). A value that only moves with time
    /// (the days late, the part of a budget that is used) is no news.
    /// </summary>
    public static bool HasNews(Alert dismissed, AlertCandidate now)
    {
        if (now.Severity > dismissed.Severity)
        {
            return true;
        }
        var before = AlertValuesJson.Read(dismissed.Values);
        if (now.Values.TryGetValue(CountValue, out var count))
        {
            return before.TryGetValue(CountValue, out var old) && count.Number > old.Number;
        }
        return now.Values.Any(value => value.Value.Type == AlertValueType.Date &&
                                       before.TryGetValue(value.Key, out var old) && old.Date != value.Value.Date);
    }
}
