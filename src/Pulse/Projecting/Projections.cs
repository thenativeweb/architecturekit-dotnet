using Pulse.Annotations;

namespace Pulse.Projecting;

/// <summary>
///   Marks projections that generate many uniquely identified instances.
/// </summary>
public abstract record CollectionProjection<T, TId> : Projection<T> where T : class
{
    public TId Id { get; protected init; } = default!;

    /// <summary>
    ///   This is used by the projector to determine which instance to load and update.
    /// </summary>
    public abstract TId GetId(Event @event);
}

/// <summary>
///   Marks projections that aggregate arbitrary event data into a single instance.
/// </summary>
public abstract record InstanceProjection<T> : Projection<T> where T : class;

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

public interface IProjectable<T>
{
    public T Project(Event @event);
}

