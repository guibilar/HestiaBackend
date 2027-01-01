using System.Reflection;
using Hestia.Contracts;
using Hestia.Modules.Alerts.Contracts;
using Hestia.Platform.Events;
using Hestia.Platform.Health;
using Hestia.Platform.Modules;
using Hestia.Platform.Persistence;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine;
using Wolverine.ErrorHandling;

namespace Hestia.Api.Events;

/// <summary>The <c>Events</c> settings of the host.</summary>
public sealed class EventsOptions
{
    public const string SectionName = "Events";

    /// <summary>
    /// A debug consumer logs every event at Information level. The host reads it for each
    /// event, so a change in appsettings.json takes effect without a restart.
    /// </summary>
    public bool LogAll { get; set; }

    /// <summary>The module outbox sender: durable module events (T38).</summary>
    public OutboxOptions Outbox { get; set; } = new();
}

/// <summary>
/// Events in the host (D7), with Wolverine. All events are module events, in process: a module raises them on its
/// DbContext, and the platform publishes them after the commit (<see cref="ModuleEventsInterceptor"/>), from the
/// module's outbox (durable events, T38) or to Wolverine local queues. The finance events are module events too: the
/// Finance module raises them. The host uses no message broker.
/// <para>A consumer is a Wolverine handler (a public class whose name ends in "Consumer", with a <c>Consume</c> method)
/// in a module project.</para>
/// </summary>
public static class HestiaEvents
{
    public static WebApplicationBuilder AddHestiaEvents(this WebApplicationBuilder builder, IReadOnlyList<IModule> modules)
    {
        builder.Services.AddOptions<EventsOptions>().BindConfiguration(EventsOptions.SectionName)
            .Validate(options => options.Outbox.PollInterval > TimeSpan.Zero && options.Outbox.RetryDelay > TimeSpan.Zero,
                $"{EventsOptions.SectionName}:Outbox:PollInterval and RetryDelay must be more than zero.")
            .Validate(options => options.Outbox.MaxAttempts >= 1,
                $"{EventsOptions.SectionName}:Outbox:MaxAttempts must be 1 or more.")
            .Validate(options => options.Outbox.WarnAfter > TimeSpan.Zero,
                $"{EventsOptions.SectionName}:Outbox:WarnAfter must be more than zero.")
            .ValidateOnStart();
        // Before the modules register their DbContexts: the platform keeps these (TryAdd).
        builder.Services.AddScoped<IEventPublisher, WolverineEventPublisher>();
        // Durable module events (T38): the outbox format, and the sender that delivers the rows.
        builder.Services.AddSingleton<IModuleEventSerializer>(new ModuleEventSerializer(HestiaEvents.ModuleEventTypes(modules)));
        builder.Services.AddHostedService<ModuleOutboxSender>();
        // T37: the event health in /health/ready (Degraded, so the apps still work), and the command that retries the
        // stuck outbox rows.
        builder.Services.AddHealthChecks()
            .AddCheck<ModuleOutboxHealthCheck>(ModuleOutboxHealthCheck.Name, failureStatus: HealthStatus.Degraded, tags: [HealthTags.Ready]);
        builder.Services.AddSingleton<IModuleCommand, RetryOutboxCommand>();
        // T80: the same problems as alerts on Today ("Needs attention", module System).
        builder.Services.AddScoped<IAlertSource, SystemHealthAlerts>();
        // The setup reads the Events settings when the host starts (an extension from the container), so it sees the
        // final configuration, test settings included.
        builder.Services.AddSingleton<IWolverineExtension>(services =>
            new HestiaEventsSetup(modules, services.GetServices<ModuleDatabase>().ToList()));
        builder.UseWolverine(_ => { });
        return builder;
    }

    /// <summary>All event types: the events in each module's <c>.Contracts</c> assembly.</summary>
    public static IReadOnlyList<Type> EventTypes(IEnumerable<IModule> modules) => ModuleEventTypes(modules);

    /// <summary>The events in each module's <c>.Contracts</c> assembly: the events that a module can raise.</summary>
    public static IReadOnlyList<Type> ModuleEventTypes(IEnumerable<IModule> modules)
    {
        var types = new List<Type>();
        foreach (var module in modules)
        {
            var name = module.GetType().Assembly.GetName().Name + ".Contracts";
            var contracts = Assembly.Load(new AssemblyName(name));
            types.AddRange(contracts.GetExportedTypes().Where(type =>
                type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false } &&
                typeof(IIntegrationEvent).IsAssignableFrom(type)));
        }
        return types.Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
    }
}

/// <summary>The Wolverine setup of the host: handler discovery, the retries, and the debug consumer.</summary>
internal sealed class HestiaEventsSetup(
    IReadOnlyList<IModule> modules,
    IReadOnlyList<ModuleDatabase> databases) : IWolverineExtension
{
    public void Configure(WolverineOptions wolverine)
    {
        // Explicit, so a test host finds the same handlers (Wolverine otherwise guesses from the call stack).
        wolverine.ApplicationAssembly = typeof(HestiaEvents).Assembly;
        foreach (var assembly in modules.Select(module => module.GetType().Assembly).Distinct())
        {
            wolverine.Discovery.IncludeAssembly(assembly);
        }

        // A module DbContext is a lambda registration (AddDbContext), which Wolverine cannot build in its generated
        // code. Wolverine 6 refuses service location by default, so an idempotent consumer that takes its module's
        // DbContext (T36) would fail. Allow it for each module DbContext.
        foreach (var database in databases)
        {
            wolverine.CodeGeneration.AlwaysUseServiceLocationFor(database.ContextType);
        }

        // T39: load the pre-generated handler types (Internal/Generated, "codegen write"). A handler without a
        // pre-generated type (a test consumer, or code not written yet) is still compiled at its first message.
        wolverine.CodeGeneration.TypeLoadMode = TypeLoadMode.Auto;

        ConsumerRetries.Apply(wolverine);

        // Always registered, and quiet unless LogAll is on: the setting can change without a restart, and the set of
        // consumers does not depend on it.
        foreach (var eventType in HestiaEvents.EventTypes(modules))
        {
            wolverine.Discovery.IncludeType(typeof(EventLog<>).MakeGenericType(eventType));
        }
    }
}

/// <summary>
/// The retry policy for consumers (T52). Without a policy, Wolverine 6 tries a message once: the first failure moves it to
/// the error queue (nothing for a local queue, because the host has no Wolverine message storage).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>A short database failure gets <see cref="Delays"/>.Length more tries in the same delivery, after these
/// delays: a failed save (<see cref="DbUpdateException"/>, also the inbox key of a duplicate delivery at the same time),
/// a transient PostgreSQL error, or the end of the retries of the EF Core execution strategy.</item>
/// <item>After the last try, and at once for all other errors (a bug does not go away with a retry), Wolverine moves the
/// message to the error queue and logs an error ("was moved to the error queue"). A local queue (in-memory module
/// events; no module of the host uses them since T78): the message is dropped after the error log. The module outbox sender (<c>InvokeAsync</c>, durable events) gets the exception instead, and keeps the
/// row for its own later try (T38); <c>retry-outbox</c> sends a row again after too many tries.</item>
/// <item>A retry runs all consumers of the event again (Wolverine combines them in one handler). So every consumer that
/// changes data uses the inbox (T36).</item>
/// </list>
/// </remarks>
public static class ConsumerRetries
{
    /// <summary>The waits before the second, third, and fourth try.</summary>
    public static readonly TimeSpan[] Delays =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

    /// <summary>True for an error that a later try can fix.</summary>
    public static bool IsTransient(Exception exception) => exception switch
    {
        DbUpdateException or RetryLimitExceededException => true,
        NpgsqlException npgsql => npgsql.IsTransient,
        _ => false
    };

    internal static void Apply(WolverineOptions wolverine) =>
        wolverine.Policies.OnException(IsTransient, "Transient database error (T52)")
            .RetryWithCooldown(Delays)
            .Then.MoveToErrorQueue();
}

/// <summary>Publishes module events to their in-process consumers (Wolverine local queues).</summary>
/// <remarks>
/// A consumer has no signed-in user (D7). The publish runs without the execution context of the caller, so the HTTP
/// request of the change (<c>IHttpContextAccessor</c>) never flows into a consumer. A consumer then sees no request.
/// </remarks>
internal sealed class WolverineEventPublisher(IMessageBus bus) : IEventPublisher
{
    /// <summary>How long one outbox delivery can take (all consumers of one event).</summary>
    internal static readonly TimeSpan DeliveryTimeout = TimeSpan.FromMinutes(1);

    public ValueTask PublishAsync(object @event, CancellationToken cancellationToken = default)
    {
        if (ExecutionContext.IsFlowSuppressed())
        {
            return bus.PublishAsync(@event);
        }
        Task publish;
        using (ExecutionContext.SuppressFlow())
        {
            publish = Task.Run(() => bus.PublishAsync(@event).AsTask(), CancellationToken.None);
        }
        return new ValueTask(publish);
    }

    /// <summary>
    /// Runs all consumers of the event in this call (Wolverine <c>InvokeAsync</c>), for the outbox sender (T38). The
    /// sender runs outside any HTTP request, so the consumers see no request here either.
    /// </summary>
    public Task DeliverAsync(object @event, CancellationToken cancellationToken = default) =>
        bus.InvokeAsync(@event, cancellationToken, DeliveryTimeout);
}

/// <summary>
/// The debug consumer (<c>Events:LogAll</c>): one handler per event type, which logs the event with all its values when
/// the setting is on. It is a consumer like any other, so it shows what consumers receive.
/// </summary>
public sealed class EventLog<TEvent>(IOptionsMonitor<EventsOptions> options, ILogger<EventLog<TEvent>> logger) where TEvent : class
{
    public void Consume(TEvent message)
    {
        if (options.CurrentValue.LogAll)
        {
            logger.LogInformation("Event received: {Event}", message);
        }
    }
}
