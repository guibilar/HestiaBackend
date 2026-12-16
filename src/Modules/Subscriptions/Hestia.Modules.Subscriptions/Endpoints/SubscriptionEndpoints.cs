using Hestia.Modules.Subscriptions.Application;
using Hestia.Modules.Subscriptions.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Hestia.Modules.Subscriptions.Endpoints;

/// <summary>The Subscriptions endpoints, under /api/subscriptions. A read-only user can call the GET endpoint only.</summary>
public static class SubscriptionEndpoints
{
    public const string Prefix = "/api/subscriptions";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var subscriptions = endpoints.MapGroup(Prefix).WithTags("Subscriptions");

        subscriptions.MapGet("/", (SubscriptionService service, CancellationToken cancellationToken) => service.ListAsync(cancellationToken))
            .WithName("ListSubscriptions")
            .WithSummary("The recurring payments that Finance found, each with the decision of the user (New, Tracked, or Ignored).")
            .WithDescription("The new ones first, then the tracked ones, then the ignored ones; the stopped ones last in each " +
                "group; then the most expensive a year first. trackedMonthly and trackedYearly add the tracked ones that are " +
                "not stopped.");

        subscriptions.MapPut("/{id}", (string id, SubscriptionRequest request, SubscriptionService service,
                CancellationToken cancellationToken) => service.SetAsync(id, request, cancellationToken))
            .WithName("SetSubscription")
            .WithSummary("Tracks or ignores a recurring payment, with an optional name, reminder, and notes.")
            .WithDescription("404 when Finance does not find the payment now. remindDaysBefore (0 to 60) makes an alert that " +
                "many days before each charge.");

        subscriptions.MapDelete("/{id}", async Task<NoContent> (string id, SubscriptionService service, CancellationToken cancellationToken) =>
            {
                await service.ResetAsync(id, cancellationToken);
                return TypedResults.NoContent();
            })
            .WithName("ResetSubscription")
            .WithSummary("Removes the decision about a recurring payment: it is New again.");
    }
}
