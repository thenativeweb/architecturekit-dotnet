namespace Pulse.Projecting;

public interface IReducer<TProjection, TId, TEvent> where TProjection : IUnique<TId> where TEvent : class, IEventData;

/// <summary>
///     Creates a new projection, typically used to project events starting a unique subject.
/// </summary>
public interface ICreatingReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public TProjection Create(Event<TEvent> @event);
}

/// <summary>
///     Updates an existing projection representing a unique subject. Returning null represents deletion.
/// </summary>
public interface IUpdatingReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public TProjection? Apply(TProjection projection, Event<TEvent> @event);

    public TId GetId(Event<TEvent> @event);
}

/// <summary>
///     Creates a new projection if not existing, otherwise updates an existing one.
///     This is used for cross-subject projections.
/// </summary>
public interface IUpsertReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public TProjection Apply(TProjection? projection, Event<TEvent> @event);

    public TId GetId(Event<TEvent> @event);
}
