using Hestia.Contracts;

namespace Hestia.Modules.Finance.Application.Events;

/// <summary>
/// The events of the current request (T04, D7). A service raises an event before the save that stores its change, or
/// inside a <see cref="FinanceChanges"/> unit, and the finance DbContext writes the event to the module outbox in that
/// save: the change and the event commit together, or neither does. After the commit, the host delivers the event to
/// its consumers in the other modules.
/// </summary>
public interface IFinanceEvents
{
    /// <summary>Queues an event for the next save of the request.</summary>
    void Raise(IIntegrationEvent @event);

    /// <summary>Forgets the queued events (a unit of work starts again after a database failure).</summary>
    void Clear();
}

/// <summary>
/// The scoped list of raised events. The finance DbContext takes them in each save, and raises them as module events
/// (<c>ModuleDbContext.RaiseEvent</c>).
/// </summary>
public sealed class FinanceEventCollector : IFinanceEvents
{
    private readonly List<IIntegrationEvent> _pending = [];

    public void Raise(IIntegrationEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);
        // Hestia consumers handle each event once by its EventId (Hestia T36). The event types set a new one for each
        // event by default: an empty one is a bug in the code that made the event.
        if (@event.EventId == Guid.Empty)
        {
            throw new ArgumentException($"The event {@event.GetType().Name} has no EventId.", nameof(@event));
        }
        _pending.Add(@event);
    }

    public void Clear() => _pending.Clear();

    /// <summary>Takes the events for the save that starts now.</summary>
    public IReadOnlyList<IIntegrationEvent> TakePending()
    {
        var events = _pending.ToList();
        _pending.Clear();
        return events;
    }
}
