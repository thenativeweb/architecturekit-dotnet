using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using EventSourcingKit.Replaying;
using Microsoft.Extensions.Options;

namespace EventSourcingKit.Store;

/// <summary>
///   A convenient wrapper for the EventSourcingDb client
/// </summary>
internal sealed class EventStore(
    IClient client,
    IEventConverter eventConverter,
    IEventTypeConverter eventTypeConverter,
    IReducerProvider reducerProvider,
    IOptions<EventSourcingKitOptions> options
) : IEventStore
{
    private readonly EventSourcingKitOptions _options = options.Value;

    // Both methods are referenced via nameof and are guaranteed to exist on this
    // type, so these reflection lookups never return null.
    private static readonly MethodInfo ApplyEventToUniqueStateMethod =
        typeof(EventStore).GetMethod(
            nameof(ApplyEventToUniqueState),
            BindingFlags.NonPublic | BindingFlags.Instance
        )!;

    private static readonly MethodInfo ApplyEventToStateMethod =
        typeof(EventStore).GetMethod(
            nameof(ApplyEventToState),
            BindingFlags.NonPublic | BindingFlags.Instance
        )!;

    private static readonly ConcurrentDictionary<
        (Type StateType, Type IdType, Type EventDataType),
        Func<EventStore, object?, object, object?>
    > ApplyEventToUniqueStateInvokers = new();

    private static readonly ConcurrentDictionary<
        (Type StateType, Type EventDataType),
        Func<EventStore, object?, object, object?>
    > ApplyEventToStateInvokers = new();

    private static Func<EventStore, object?, object, object?> GetApplyEventToUniqueStateInvoker(
        Type stateType,
        Type idType,
        Type eventDataType
    )
    {
        return ApplyEventToUniqueStateInvokers.GetOrAdd(
            (stateType, idType, eventDataType),
            static key =>
            {
                var genericMethod = ApplyEventToUniqueStateMethod.MakeGenericMethod(
                    key.StateType, key.IdType, key.EventDataType
                );
                return BuildInvoker(genericMethod, key.StateType, key.EventDataType);
            }
        );
    }

    private static Func<EventStore, object?, object, object?> GetApplyEventToStateInvoker(
        Type stateType,
        Type eventDataType
    )
    {
        return ApplyEventToStateInvokers.GetOrAdd(
            (stateType, eventDataType),
            static key =>
            {
                var genericMethod = ApplyEventToStateMethod.MakeGenericMethod(
                    key.StateType, key.EventDataType
                );
                return BuildInvoker(genericMethod, key.StateType, key.EventDataType);
            }
        );
    }

    private static Func<EventStore, object?, object, object?> BuildInvoker(
        MethodInfo genericMethod,
        Type stateType,
        Type eventDataType
    )
    {
        var instanceParam = Expression.Parameter(typeof(EventStore), "instance");
        var stateParam = Expression.Parameter(typeof(object), "state");
        var eventParam = Expression.Parameter(typeof(object), "@event");

        var eventType = typeof(Event<>).MakeGenericType(eventDataType);

        var call = Expression.Call(
            instanceParam,
            genericMethod,
            Expression.Convert(stateParam, stateType),
            Expression.Convert(eventParam, eventType)
        );

        var body = Expression.Convert(call, typeof(object));

        return Expression.Lambda<Func<EventStore, object?, object, object?>>(
            body, instanceParam, stateParam, eventParam
        ).Compile();
    }

    public async Task Ping(CancellationToken cancellationToken = default)
    {
        await client.PingAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task VerifyApiToken(CancellationToken cancellationToken = default)
    {
        await client.VerifyApiTokenAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyCollection<Event>> StoreEvents(
        IEnumerable<EventCandidate> eventCandidates,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    )
    {
        var candidates = eventCandidates
            .Select(c => new EventSourcingDb.Types.EventCandidate(
                    Subject: c.Subject.PrependPrefix(_options.SubjectPrefix),
                    Type: EventTypeHelper.GetTypeFor(c.Data),
                    Data: c.Data,
                    Source: _options.Source
                )
            );

        var conditions = preconditions?
            .Select(p => p switch
                {
                    IsSubjectPristinePrecondition pristine =>
                        EventSourcingDb.Types.Precondition.IsSubjectPristinePrecondition(pristine.Subject),
                    IsSubjectPopulatedPrecondition populated =>
                        EventSourcingDb.Types.Precondition.IsSubjectPopulatedPrecondition(populated.Subject),
                    IsSubjectOnEventIdPrecondition eventId =>
                        EventSourcingDb.Types.Precondition.IsSubjectOnEventIdPrecondition(
                            eventId.Subject, eventId.EventId.ToString()
                        ),
                    IsEventQlQueryTruePrecondition eventQl =>
                        EventSourcingDb.Types.Precondition.IsEventQlQueryTruePrecondition(eventQl.Query),
                    _ => throw new ArgumentOutOfRangeException(nameof(p), p, null)
                }
            );

        var events = await client.WriteEventsAsync(candidates, conditions, cancellationToken).ConfigureAwait(false);

        return [.. events.Select(e => eventConverter.Convert(e, _options.SubjectPrefix is not null))];
    }

    public async Task<Event> StoreEvent(
        EventCandidate eventCandidate,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    )
    {
        var events = await StoreEvents(
            [eventCandidate],
            preconditions,
            cancellationToken
        ).ConfigureAwait(false);

        return events.Single();
    }

    public async IAsyncEnumerable<Event> GetEvents(
        Subject subject,
        ReadEventsOptions? readEventsOptions = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        var events = client.ReadEventsAsync(
            subject.PrependPrefix(_options.SubjectPrefix),
            readEventsOptions ?? new ReadEventsOptions(true),
            cancellationToken
        );

        await foreach (var @event in events.ConfigureAwait(false))
        {
            yield return eventConverter.Convert(@event, _options.SubjectPrefix is not null);
        }
    }

    public async IAsyncEnumerable<Event> ObserveEvents(
        Subject subject,
        ObserveEventsOptions? observeEventsOptions = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        var events = client.ObserveEventsAsync(
            subject.PrependPrefix(_options.SubjectPrefix),
            observeEventsOptions ?? new ObserveEventsOptions(true),
            cancellationToken
        );

        await foreach (var @event in events.ConfigureAwait(false))
        {
            yield return eventConverter.Convert(@event, _options.SubjectPrefix is not null);
        }
    }

    public async IAsyncEnumerable<T?> RunEventQlQuery<T>(
        string query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        if (typeof(T) == typeof(Event))
        {
            await foreach (var @event in client.RunEventQlQueryAsync<T>(query, cancellationToken).ConfigureAwait(false))
            {
                // T is Event in this branch and the query yields non-null events, so
                // cast back to the underlying EventSourcingDB event type for conversion.
                yield return (T)(object)eventConverter.Convert(
                    (EventSourcingDb.Types.Event)(object)@event!,
                    _options.SubjectPrefix is not null
                );
            }
        }
        else
        {
            await foreach (var @event in client.RunEventQlQueryAsync<T>(query, cancellationToken).ConfigureAwait(false))
            {
                yield return @event;
            }
        }
    }

    public async Task RegisterEventSchema(
        string eventType,
        JsonElement schema,
        CancellationToken token = default
    )
    {
        await client.RegisterEventSchemaAsync(eventType, schema, token).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<Subject> GetSubjects(
        Subject baseSubject,
        [EnumeratorCancellation] CancellationToken token = default
    )
    {
        // GetSubjects returns the subjects below the base subject as well, as it
        // always has; the client SDK reads the base subject alone unless asked to
        // be recursive.
        var subjects = client.ReadSubjectsAsync(
            baseSubject.PrependPrefix(_options.SubjectPrefix),
            new ReadSubjectsOptions(Recursive: true),
            token
        );
        await foreach (var subject in subjects.ConfigureAwait(false))
        {
            yield return Subject.Parse(subject, _options.SubjectPrefix is not null);
        }
    }

    public async IAsyncEnumerable<EventType> GetEventTypes(
        [EnumeratorCancellation] CancellationToken token = default
    )
    {
        var eventTypes = client.ReadEventTypesAsync(token);
        await foreach (var eventType in eventTypes.ConfigureAwait(false))
        {
            yield return eventTypeConverter.Convert(eventType);
        }
    }

    public async Task<EventType> GetEventType(
        string type,
        CancellationToken token = default
    )
    {
        var eventType = await client.ReadEventTypeAsync(type, token).ConfigureAwait(false);

        return eventTypeConverter.Convert(eventType);
    }

    public IAsyncEnumerable<TState> Replay<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var events = GetEvents(
            subject,
            new ReadEventsOptions(true),
            cancellationToken
        );

        return GetAuditTrailFromEvents<TState, TId>(events, cancellationToken);
    }

    public IAsyncEnumerable<TState> Replay<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State
    {
        var events = GetEvents(
            subject,
            new ReadEventsOptions(true),
            cancellationToken
        );

        return GetAuditTrailFromEvents<TState>(events, cancellationToken);
    }

    public async Task<TState> ReplayToCurrentState<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        return await Replay<TState, TId>(subject, cancellationToken).LastAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TState> ReplayToCurrentState<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State
    {
        return await Replay<TState>(subject, cancellationToken).LastAsync(cancellationToken).ConfigureAwait(false);
    }

    public IAsyncEnumerable<TState> Replay<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var events = RunEventQlQuery<EventSourcingDb.Types.Event>(
            query,
            cancellationToken
        );

        var convertedEvents = ConvertEvents(events, cancellationToken);

        return GetAuditTrailFromEvents<TState, TId>(convertedEvents, cancellationToken);
    }

    public IAsyncEnumerable<TState> Replay<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State
    {
        var events = RunEventQlQuery<EventSourcingDb.Types.Event>(
            query,
            cancellationToken
        );

        var convertedEvents = ConvertEvents(events, cancellationToken);

        return GetAuditTrailFromEvents<TState>(convertedEvents, cancellationToken);
    }

    public async Task<TState> ReplayToCurrentState<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        return await Replay<TState, TId>(query, cancellationToken).LastAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TState> ReplayToCurrentState<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State
    {
        return await Replay<TState>(query, cancellationToken).LastAsync(cancellationToken).ConfigureAwait(false);
    }

    private async IAsyncEnumerable<TState> GetAuditTrailFromEvents<TState, TId>(
        IAsyncEnumerable<Event> events,
        [EnumeratorCancellation] CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        TState? lastState = null;
        await foreach (var @event in events.ConfigureAwait(false))
        {
            var genericEvent = @event.ToGenericEvent();

            var invoker = GetApplyEventToUniqueStateInvoker(
                typeof(TState), typeof(TId), @event.Data.GetType()
            );
            var newState = (TState?)invoker(this, lastState, genericEvent);

            if (newState is null)
            {
                continue; // Skip events for which no reducer was found.
            }

            lastState = newState;

            yield return newState;
        }
    }

    private async IAsyncEnumerable<TState> GetAuditTrailFromEvents<TState>(
        IAsyncEnumerable<Event> events,
        [EnumeratorCancellation] CancellationToken cancellationToken
    ) where TState : State
    {
        TState? lastState = null;
        await foreach (var @event in events.ConfigureAwait(false))
        {
            var genericEvent = @event.ToGenericEvent();

            var invoker = GetApplyEventToStateInvoker(typeof(TState), @event.Data.GetType());
            var newState = (TState?)invoker(this, lastState, genericEvent);

            if (newState is null)
            {
                continue; // Skip events for which no reducer was found.
            }

            lastState = newState;

            yield return newState;
        }
    }

    private TState? ApplyEventToUniqueState<TState, TId, TEvent>(
        TState? state,
        Event<TEvent> @event
    ) where TState : State<TId> where TEvent : class, IEventData
    {
        var reducer = reducerProvider.GetStateReducer<TState, TId, TEvent>();
        if (reducer is null)
        {
            return null;
        }

        switch (reducer)
        {
            case Replaying.ICreateReducer<TState, TId, TEvent> creationReducer:
                return creationReducer.Create(@event) with { Event = @event.ToEvent() };
            case Replaying.IUpdateReducer<TState, TId, TEvent> updateReducer:
            {
                if (state is null)
                {
                    throw new InvalidOperationException(
                        $"Expected existing state of type '{typeof(TState).FullName}' for update event '{@event.Type}', " +
                        "but state was null. Ensure a create reducer is registered."
                    );
                }

                return updateReducer.Apply(state, @event) with { Event = @event.ToEvent() };
            }
            default:
                throw new NotSupportedException(
                    $"Deletion is not supported on the write-side for state '{typeof(TState).FullName}'."
                );
        }
    }

    private TState? ApplyEventToState<TState, TEvent>(
        TState? state,
        Event<TEvent> @event
    ) where TState : State where TEvent : class, IEventData
    {
        var reducer = reducerProvider.GetStateReducer<TState, TEvent>();
        if (reducer is null)
        {
            return null;
        }

        switch (reducer)
        {
            case IUpsertReducer<TState, TEvent> upsert:
                return upsert.Apply(state, @event) with { Event = @event.ToEvent() };
            default:
                throw new InvalidOperationException(
                    $"Unexpected reducer type '{reducer.GetType().FullName}' for state '{typeof(TState).FullName}'."
                );
        }
    }

    private async IAsyncEnumerable<Event> ConvertEvents(
        IAsyncEnumerable<EventSourcingDb.Types.Event?> events,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        await foreach (var @event in events.ConfigureAwait(false))
        {
            if (@event is null)
            {
                continue;
            }

            yield return eventConverter.Convert(@event, _options.SubjectPrefix is not null);
        }
    }
}
