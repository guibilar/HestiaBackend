using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Subscriptions.Contracts;

namespace Hestia.Modules.Subscriptions.Application;

/// <summary>
/// The Subscriptions alert rules, each opening <c>/subscriptions</c>:
/// <list type="bullet">
/// <item><c>subscriptions.renewal.&lt;id&gt;</c> (Warning): a tracked subscription with a reminder, whose next charge is
/// today or in the next <c>RemindDaysBefore</c> days;</item>
/// <item><c>subscriptions.new</c> (Neutral): recurring payments that Finance found and that the user did not look at yet.</item>
/// </list>
/// </summary>
public sealed class RenewalAlerts(SubscriptionService service) : IAlertSource
{
    public const string SourceName = "Subscriptions.Renewals";
    public const string ModuleName = "Subscriptions";
    public const string RenewalPrefix = "subscriptions.renewal.";
    public const string NewKey = "subscriptions.new";
    public const string Link = "/subscriptions";

    public string Name => SourceName;

    public string Module => ModuleName;

    /// <summary>After Inbox (150).</summary>
    public int Order => 160;

    public async Task<AlertCheckResult> CheckAsync(AlertCheckContext context, CancellationToken cancellationToken)
    {
        var entries = await service.EntriesAsync(cancellationToken);
        var alerts = new List<AlertCandidate>();
        foreach (var entry in entries)
        {
            if (entry is { Decision: SubscriptionDecision.Tracked, Stopped: false, Choice.RemindDaysBefore: { } days })
            {
                var next = DateOnly.FromDateTime(entry.Payment.NextDate);
                if (next >= context.Date && next <= context.Date.AddDays(days))
                {
                    alerts.Add(Renewal(entry, next));
                }
            }
        }

        var fresh = entries.Count(e => e is { Decision: SubscriptionDecision.New, Stopped: false });
        if (fresh > 0)
        {
            alerts.Add(new AlertCandidate(NewKey, "new-subscriptions", "Recurring payments to review",
                fresh == 1 ? "{count} new recurring payment to review" : "{count} new recurring payments to review",
                new Dictionary<string, AlertValue> { ["count"] = AlertValue.Count(fresh) },
                AlertSeverity.Neutral, Link, "3|new"));
        }
        // The prefix of the renewals, and the key of the review alert (a prefix that matches only itself).
        return new AlertCheckResult(alerts, [RenewalPrefix, NewKey]);
    }

    public static AlertCandidate Renewal(SubscriptionEntry entry, DateOnly next)
    {
        var values = new Dictionary<string, AlertValue>
        {
            ["name"] = AlertValue.Plain(entry.Name),
            ["date"] = AlertValue.Day(next),
            ["amount"] = AlertValue.Money(entry.Payment.Amount)
        };
        var text = entry.Payment.VariableAmount ? "{name} renews on {date}: about {amount}" : "{name} renews on {date}: {amount}";
        return new AlertCandidate($"{RenewalPrefix}{entry.Id}", "renewal", "Subscription renews soon", text, values,
            AlertSeverity.Warning, Link, $"1|{next:yyyy-MM-dd}|{entry.Name}|{entry.Id}");
    }
}
