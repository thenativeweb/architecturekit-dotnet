using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Projecting;

public interface IReducer<TProjection, TId, TEvent> where TProjection : IUnique<TId> where TEvent : class, IEventData;

/// <summary>
///     Creates a new projection, typically used to project events starting a unique subject.
/// </summary>
public interface ICreateReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public TProjection Create(Event<TEvent> @event);
}

/// <summary>
///     Creates a new projection asynchronously, typically used to project events starting a unique subject.
///     Use this when the reducer needs to perform async operations like calling external APIs or databases.
/// </summary>
public interface IAsyncCreateReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public Task<TProjection> Create(Event<TEvent> @event, CancellationToken cancellationToken);
}

/// <summary>
///     Updates an existing projection representing a unique subject.
/// </summary>
public interface IUpdateReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public TProjection Apply(TProjection projection, Event<TEvent> @event);

    public TId GetId(Event<TEvent> @event);
}

/// <summary>
///     Updates an existing projection asynchronously representing a unique subject.
///     Use this when the reducer needs to perform async operations like calling external APIs or databases.
/// </summary>
public interface IAsyncUpdateReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public Task<TProjection> Apply(TProjection projection, Event<TEvent> @event, CancellationToken cancellationToken);

    public TId GetId(Event<TEvent> @event);
}

/// <summary>
///     Deletes an existing projection representing a unique subject.
/// </summary>
public interface IDeleteReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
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

/// <summary>
///     Creates a new projection if not existing, otherwise updates an existing one asynchronously.
///     This is used for cross-subject projections.
///     Use this when the reducer needs to perform async operations like calling external APIs or databases.
/// </summary>
public interface IAsyncUpsertReducer<TProjection, TId, TEvent> : IReducer<TProjection, TId, TEvent>
    where TProjection : IUnique<TId> where TEvent : class, IEventData
{
    public Task<TProjection> Apply(TProjection? projection, Event<TEvent> @event, CancellationToken cancellationToken);

    public TId GetId(Event<TEvent> @event);
}

