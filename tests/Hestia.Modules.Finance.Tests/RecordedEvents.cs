using System.Collections.Concurrent;
using Hestia.Contracts;
using Hestia.Modules.Finance.Application.Events;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hestia.Modules.Finance.Tests;

/// <summary>
/// Takes the place of the finance event collector: it keeps each raised event, so a test can read the events right after
/// the request. These events do not go to the outbox.
/// </summary>
public sealed class RecordedEvents : IFinanceEvents
{
    public ConcurrentQueue<IIntegrationEvent> All { get; } = new();

    public void Raise(IIntegrationEvent @event) => All.Enqueue(@event);

    public void Clear() { }

    public void Register(IServiceCollection services) =>
        services.Replace(ServiceDescriptor.Scoped<IFinanceEvents>(_ => this));
}
