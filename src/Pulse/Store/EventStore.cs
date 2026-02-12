using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EventSourcingDb;
using EventSourcingDb.Types;
using Microsoft.Extensions.Options;
using Pulse.Replaying;

namespace Pulse.Store;

/// <summary>
///   A convenient wrapper for the EventSourcingDb client
/// </summary>
internal class EventStore(
    IClient client,
    IEventConverter eventConverter,
    IEventTypeConverter eventTypeConverter,
    IReducerProvider reducerProvider,
    IOptions<PulseOptions> options
) : IEventStore
{
    private readonly PulseOptions _options = options.Value;

    public async Task Ping(CancellationToken cancellationToken = default)
    {
        await client.PingAsync(cancellationToken);
    }

    public async Task VerifyApiToken(CancellationToken cancellationToken = default)
    {
        await client.VerifyApiTokenAsync(cancellationToken);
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

        var events = await client.WriteEventsAsync(candidates, conditions, cancellationToken);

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
        );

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

        await foreach (var @event in events)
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

        await foreach (var @event in events)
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
            await foreach (var @event in client.RunEventQlQueryAsync<T>(query, cancellationToken))
            {
                yield return (T)(object)eventConverter.Convert(
                    (EventSourcingDb.Types.Event)(object)@event!,
                    _options.SubjectPrefix is not null
                );
            }
        }
        else
        {
            await foreach (var @event in client.RunEventQlQueryAsync<T>(query, cancellationToken))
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
        await client.RegisterEventSchemaAsync(eventType, schema, token);
    }

    public async IAsyncEnumerable<Subject> GetSubjects(
        Subject baseSubject,
        [EnumeratorCancellation] CancellationToken token = default
    )
    {
        var subjects = client.ReadSubjectsAsync(
            baseSubject.PrependPrefix(_options.SubjectPrefix),
            token
        );
        await foreach (var subject in subjects)
        {
            yield return Subject.Parse(subject, _options.SubjectPrefix is not null);
        }
    }

    public async IAsyncEnumerable<EventType> GetEventTypes(
        [EnumeratorCancellation] CancellationToken token = default
    )
    {
        var eventTypes = client.ReadEventTypesAsync(token);
        await foreach (var eventType in eventTypes)
        {
            yield return eventTypeConverter.Convert(eventType);
        }
    }

    public async Task<EventType> GetEventType(
        string type,
        CancellationToken token = default
    )
    {
        var eventType = await client.ReadEventTypeAsync(type, token);

        return eventTypeConverter.Convert(eventType);
    }

    public async Task<IReadOnlyCollection<TState>> Replay<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var events = GetEvents(
            subject,
            new ReadEventsOptions(true),
            cancellationToken
        );

        return await GetAuditTrailFromEvents<TState, TId>(events, cancellationToken);
    }

    public async Task<TState> ReplayToCurrentState<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var auditTrail = await Replay<TState, TId>(subject, cancellationToken);

        return auditTrail.Last();
    }


    public async Task<IReadOnlyCollection<TState>> Replay<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var events = RunEventQlQuery<Event>(
            query,
            cancellationToken
        );

        if (events is null)
        {
            throw new Exception("Query did not return any events.");
        }

        return await GetAuditTrailFromEvents<TState, TId>(events, cancellationToken);
    }

    public async Task<TState> ReplayToCurrentState<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        var auditTrail = await Replay<TState, TId>(query, cancellationToken);

        return auditTrail.Last();
    }

    private async Task<IReadOnlyCollection<TState>> GetAuditTrailFromEvents<TState, TId>(
        IAsyncEnumerable<Event> events,
        CancellationToken cancellationToken
    ) where TState : State<TId>
    {
        List<TState> states = [];
        await foreach (var @event in events.WithCancellation(cancellationToken))
        {
            var lastState = states.LastOrDefault();
            var genericEvent = @event.ToGenericEvent();

            var method = typeof(EventStore).GetMethod(
                nameof(ApplyEvent), BindingFlags.NonPublic | BindingFlags.Instance
            );
            var genericMethod = method!.MakeGenericMethod(typeof(TState), typeof(TId), @event.Data.GetType());
            var newState = (TState?)genericMethod.Invoke(this, [lastState, genericEvent]);

            if (newState is null)
            {
                continue; // Skip events for which no reducer was found.
            }

            states.Add(newState);
        }

        return states.AsReadOnly();
    }

    private TState? ApplyEvent<TState, TId, TEvent>(
        TState? state,
        Event<TEvent> @event
    ) where TState : State<TId> where TEvent : class, IEventData
    {
        var reducer = reducerProvider.GetReducer<TState, TId, TEvent>();

        if (reducer is null)
        {
            return null;
        }

        switch (reducer)
        {
            case ICreationReducer<TState, TId, TEvent> creationReducer:
                return creationReducer.Create(@event) with { Event = @event.ToEvent() };
            case IUpdateReducer<TState, TId, TEvent> updateReducer:
            {
                if (state is null)
                {
                    throw new Exception("Expected existing state for update event, but state was null.");
                }

                var id = updateReducer.GetId(@event);
                if (id is null || !id.Equals(state.Id))
                {
                    throw new Exception("Id mismatch.");
                }

                return updateReducer.Update(state, @event) with { Event = @event.ToEvent() };
            }
            default:
                throw new Exception("Deletion is not supported on the write-side.");
        }
    }
}
