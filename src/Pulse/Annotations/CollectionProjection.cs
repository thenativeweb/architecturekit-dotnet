using Pulse.Projecting;

namespace Pulse.Annotations;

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
