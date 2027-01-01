using Hestia.Modules.Alerts.Application;
using Hestia.Modules.Alerts.Application.Push;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Platform.Exceptions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Hestia.Modules.Alerts.Endpoints;

/// <summary>The Alerts endpoints, under /api/alerts.</summary>
public static class AlertEndpoints
{
    public const string Prefix = "/api/alerts";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        // A GET, so a read-only user can call it too.
        endpoints.MapGet(Prefix, async Task<Ok<AlertList>> (IAlertQueries alerts, CancellationToken cancellationToken,
                bool refresh = false, string? order = null) =>
                TypedResults.Ok(await alerts.GetOpenAsync(new AlertListOptions(refresh, ParseOrder(order)), cancellationToken)))
            .WithName("GetAlerts")
            .WithTags("Alerts")
            .WithSummary("The open \"Needs attention\" items of all modules.")
            .WithDescription(
                "Most severe first, then newest first; order=module gives the Today order (module order, then the order of " +
                "each module's rules, T74). Each alert has the fields of a Today attention card, and raisedAt. " +
                "The host checks the rules in the background; refresh=true checks them first (at most Alerts:RefreshWait). " +
                "A dismissed alert is not in the list.");

        endpoints.MapPost($"{Prefix}/{{alertId:guid}}/dismiss", async Task<NoContent> (Guid alertId, AlertDismissal dismissal,
                CancellationToken cancellationToken) =>
            {
                await dismissal.DismissAsync(alertId, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("DismissAlert")
            .WithTags("Alerts")
            .WithSummary("Dismisses one alert (its alertId): Today, the alert list, and the push leave it out.")
            .WithDescription(
                "It comes back as a new alert when there is news: it is more severe, it counts more things, it is about another " +
                "day, or its condition ended and started again. To dismiss it twice changes nothing. 404 for an unknown id.");

        endpoints.MapDelete($"{Prefix}/{{alertId:guid}}/dismiss", async Task<NoContent> (Guid alertId, AlertDismissal dismissal,
                CancellationToken cancellationToken) =>
            {
                await dismissal.RestoreAsync(alertId, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("RestoreAlert")
            .WithTags("Alerts")
            .WithSummary("Takes a dismissal back: the alert shows again while its condition holds. 404 for an unknown id.");
    }

    /// <summary>Maps <c>POST /api/alerts/push/test</c>: one test notification, to check the push settings.</summary>
    public static void MapPushTest(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost($"{Prefix}/push/test", async Task<NoContent> (IPushSender sender, IOptionsMonitor<PushOptions> options,
                CancellationToken cancellationToken) =>
            {
                if (!options.CurrentValue.Enabled)
                {
                    throw new InvalidInputException("push", "Push notifications are off: set Alerts:Push:Enabled, Server, and Topic.");
                }
                try
                {
                    await sender.SendAsync(new PushMessage("Hestia", "Push notifications work.", AlertSeverity.Warning,
                        string.IsNullOrWhiteSpace(options.CurrentValue.AppUrl) ? null : options.CurrentValue.AppUrl), cancellationToken);
                }
                catch (HttpRequestException exception)
                {
                    throw new InvalidInputException("push", $"The ntfy server did not take the notification: {exception.Message}");
                }
                return TypedResults.NoContent();
            })
            .WithName("TestPushNotification")
            .WithTags("Alerts")
            .WithSummary("Sends one test push notification (Alerts:Push). 400 when push is off or the server refuses it.");

    /// <summary><c>severity</c> (or nothing) or <c>module</c> (T74).</summary>
    /// <exception cref="InvalidInputException">Another value.</exception>
    private static AlertOrder ParseOrder(string? order) => order?.Trim().ToLowerInvariant() switch
    {
        null or "" or "severity" => AlertOrder.Severity,
        "module" => AlertOrder.Module,
        _ => throw new InvalidInputException("order", "Use order=severity or order=module.")
    };
}
