using System.Text.Json;
using EventSourcingDb.Types;
using Pulse.Replaying;

namespace Pulse.Store;

/// <summary>
///   Read/write façade over the underlying EventSourcingDb client, including
///   write-side replay helpers for reconstructing state from past events.
/// </summary>
public interface IEventStore
{
    /// <summary>
    ///   Performs a round-trip health check against the event store.
    /// </summary>
    public Task Ping(CancellationToken cancellationToken = default);

    /// <summary>
    ///   Verifies that the configured API token is accepted by the event store.
    /// </summary>
    public Task VerifyApiToken(CancellationToken cancellationToken = default);

    /// <summary>
    ///   Appends multiple events in a single transactional write.
    /// </summary>
    /// <param name="eventCandidates">The events to append.</param>
    /// <param name="preconditions">
    ///   Optional optimistic write guards; the write fails atomically if any
    ///   precondition is not satisfied at commit time. Use this to protect
    ///   invariants such as "no event on this subject yet" or "last event id
    ///   on this subject equals X".
    /// </param>
    /// <returns>The persisted events including their server-assigned ids and metadata.</returns>
    public Task<IReadOnlyCollection<Event>> StoreEvents(
        IEnumerable<EventCandidate> eventCandidates,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///   Appends a single event. See <see cref="StoreEvents"/> for the semantics of
    ///   <paramref name="preconditions"/>.
    /// </summary>
    /// <returns>The persisted event including its server-assigned id and metadata.</returns>
    public Task<Event> StoreEvent(
        EventCandidate eventCandidate,
        IEnumerable<Precondition>? preconditions = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///   Reads all events matching the given subject up to the current tail of
    ///   the stream. The returned sequence is finite and completes once the
    ///   tail is reached.
    /// </summary>
    public IAsyncEnumerable<Event> GetEvents(
        Subject subject,
        ReadEventsOptions? readEventsOptions = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///   Observes events on the given subject. Unlike <see cref="GetEvents"/>, the
    ///   returned sequence is open-ended and continues to yield newly appended
    ///   events until the <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public IAsyncEnumerable<Event> ObserveEvents(
        Subject subject,
        ObserveEventsOptions? observeEventsOptions = null,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///   Executes a typed EventQL query against the event store.
    /// </summary>
    /// <typeparam name="T">The expected shape of each result row.</typeparam>
    public IAsyncEnumerable<T?> RunEventQlQuery<T>(
        string query,
        CancellationToken cancellationToken = default
    );

    /// <summary>
    ///   Registers a JSON schema for the given event type. Idempotent: calling
    ///   multiple times with the same type and schema is safe.
    /// </summary>
    public Task RegisterEventSchema(
        string eventType,
        JsonElement schema,
        CancellationToken token = default
    );

    /// <summary>
    ///   Returns all subjects reachable below the given base subject.
    /// </summary>
    public IAsyncEnumerable<Subject> GetSubjects(
        Subject baseSubject,
        CancellationToken token = default
    );

    /// <summary>
    ///   Returns metadata for all event types registered in the event store.
    /// </summary>
    public IAsyncEnumerable<EventType> GetEventTypes(
        CancellationToken token = default
    );

    /// <summary>
    ///   Returns metadata for a single registered event type.
    /// </summary>
    public Task<EventType> GetEventType(
        string type,
        CancellationToken token = default
    );

    /// <summary>
    ///   Replays the events of the given subject into a stream of state
    ///   snapshots, yielding one snapshot per applied event. Use this to
    ///   observe the intermediate states of a state reconstruction, for
    ///   example for auditing or visualisation. For the final state only,
    ///   prefer <see cref="ReplayToCurrentState{TState, TId}(Subject, CancellationToken)"/>.
    /// </summary>
    /// <typeparam name="TState">The unique-subject state type being reconstructed.</typeparam>
    /// <typeparam name="TId">The identifier type of the state.</typeparam>
    public IAsyncEnumerable<TState> Replay<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    /// <inheritdoc cref="Replay{TState, TId}(Subject, CancellationToken)"/>
    /// <remarks>Cross-subject variant without an explicit identifier type.</remarks>
    public IAsyncEnumerable<TState> Replay<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State;

    /// <summary>
    ///   Replays the events of the given subject and returns only the final
    ///   state. This is the write-side equivalent of "fold" — intermediate
    ///   states are discarded. For a stream of intermediate states, use
    ///   <see cref="Replay{TState, TId}(Subject, CancellationToken)"/>.
    /// </summary>
    public Task<TState> ReplayToCurrentState<TState, TId>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    /// <inheritdoc cref="ReplayToCurrentState{TState, TId}(Subject, CancellationToken)"/>
    /// <remarks>Cross-subject variant without an explicit identifier type.</remarks>
    public Task<TState> ReplayToCurrentState<TState>(
        Subject subject,
        CancellationToken cancellationToken
    ) where TState : State;

    /// <inheritdoc cref="Replay{TState, TId}(Subject, CancellationToken)"/>
    /// <remarks>EventQL variant: events are selected by an EventQL query instead of a subject.</remarks>
    public IAsyncEnumerable<TState> Replay<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    /// <inheritdoc cref="Replay{TState}(Subject, CancellationToken)"/>
    /// <remarks>EventQL variant: events are selected by an EventQL query instead of a subject.</remarks>
    public IAsyncEnumerable<TState> Replay<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State;

    /// <inheritdoc cref="ReplayToCurrentState{TState, TId}(Subject, CancellationToken)"/>
    /// <remarks>EventQL variant: events are selected by an EventQL query instead of a subject.</remarks>
    public Task<TState> ReplayToCurrentState<TState, TId>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State<TId>;

    /// <inheritdoc cref="ReplayToCurrentState{TState}(Subject, CancellationToken)"/>
    /// <remarks>EventQL variant: events are selected by an EventQL query instead of a subject.</remarks>
    public Task<TState> ReplayToCurrentState<TState>(
        string query,
        CancellationToken cancellationToken
    ) where TState : State;
}
