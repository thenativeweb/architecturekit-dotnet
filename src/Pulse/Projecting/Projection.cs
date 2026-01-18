using Pulse.Annotations;

namespace Pulse.Projecting;

public abstract record Projection<T> : IProjectable<T> where T : class
{
    public EventMetadata EventMetadata { get; private set; } = null!;

    protected abstract T Apply(IEventData @event);

    public T Project(Event @event)
    {
        if (EventMetadata is { } metadata && @event.Id <= metadata.Id)
        {
            return this as T ?? throw new InvalidOperationException("Projection cast failed.");
        }

        EventMetadata = @event as EventMetadata ?? throw new InvalidOperationException("Event cast failed.");

        return Apply(@event.Data);
    }
}
