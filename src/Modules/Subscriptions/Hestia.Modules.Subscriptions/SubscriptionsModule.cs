using Hestia.Modules.Alerts.Contracts;
using Hestia.Modules.Calendar.Contracts;
using Hestia.Modules.Subscriptions.Application;
using Hestia.Modules.Subscriptions.Endpoints;
using Hestia.Modules.Subscriptions.Infrastructure;
using Hestia.Platform.Modules;
using Hestia.Platform.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hestia.Modules.Subscriptions;

/// <summary>
/// The Subscriptions module: what the user decided about the recurring payments that Finance finds (track or ignore), a
/// reminder before a charge, and the charges on the Calendar.
/// </summary>
public sealed class SubscriptionsModule : IModule
{
    public string Name => "Subscriptions";

    public void AddServices(IServiceCollection services, IConfiguration configuration) =>
        services.AddSubscriptionsModule(configuration);

    public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
        endpoints.MapSubscriptionsModule();
}

public static class SubscriptionsModuleExtensions
{
    /// <summary>Registers everything the Subscriptions module needs, with one call.</summary>
    public static IServiceCollection AddSubscriptionsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<SubscriptionsDbContext>(SubscriptionsDbContext.SchemaName);
        services.AddScoped<SubscriptionService>();
        services.AddScoped<IAlertSource, RenewalAlerts>();
        services.AddScoped<ICalendarSource, SubscriptionsCalendar>();
        return services;
    }

    /// <summary>Maps the Subscriptions endpoints under /api/subscriptions.</summary>
    public static IEndpointRouteBuilder MapSubscriptionsModule(this IEndpointRouteBuilder endpoints)
    {
        SubscriptionEndpoints.Map(endpoints);
        return endpoints;
    }
}
