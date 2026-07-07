using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using EventSourcingKit.Replaying;

namespace EventSourcingKit.Store;

public interface IEventStore
{
    public Task Ping(CancellationToken cancellationToken = default);

    public Task VerifyApiToken(CancellationToken cancellationToken = default);

    public Task<IReadOnlyCollection<Event>> StoreEvents(
        IEnumerable<EventCandidate> eventCandidates,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    );

    public Task<Event> StoreEvent(
        EventCandidate eventCandidate,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    );

    public IAsyncEnumerable<Event> GetEvents(
        Subject subject,
        ReadEventsOptions? readEventsOptions = null,
        CancellationToken cancellationToken = default
    );

    public IAsyncEnumerable<Event> ObserveEvents(
        Subject subject,
        ObserveEventsOptions? observeEventsOptions = null,
        CancellationToken cancellationToken = default
    );

    public IAsyncEnumerable<T?> RunEventQlQuery<T>(
        string query,
        CancellationToken cancellationToken = default
    );

    public Task RegisterEventSchema(
        string eventType,
        JsonElement schema,
        CancellationToken token = default
    );

    public IAsyncEnumerable<Subject> GetSubjects(
        Subject baseSubject,
        CancellationToken token = default
    );

    public IAsyncEnumerable<EventType> GetEventTypes(
        CancellationToken token = default
    );

    public Task<EventType> GetEventType(
        string type,
        CancellationToken token = default
    );

    public IAsyncEnumerable<TState> Replay<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    public IAsyncEnumerable<TState> Replay<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State;

    public Task<TState> ReplayToCurrentState<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    public Task<TState> ReplayToCurrentState<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State;

    public IAsyncEnumerable<TState> Replay<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    public IAsyncEnumerable<TState> Replay<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State;

    public Task<TState> ReplayToCurrentState<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    public Task<TState> ReplayToCurrentState<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State;
}
