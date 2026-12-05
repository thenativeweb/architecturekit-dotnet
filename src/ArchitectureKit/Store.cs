using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit;

/// <summary>
/// Reads from and writes to EventSourcingDB.
/// </summary>
/// <remarks>
/// The store checks the hash of every event it reads, before any upcaster or rule sees it, and an
/// event whose hash does not match its content makes reading fail with an
/// <see cref="UnverifiedException"/>. To check signatures as well, or to turn this off, see
/// <see cref="StoreOptions"/>.
/// </remarks>
public sealed class Store
{
    // What every Ed25519 public key in the PKIX format starts with: the structure of the key and
    // the identifier of the algorithm, 1.3.101.112. DER encodes it in exactly one way, so a key
    // that starts with it and has the length of one is one.
    private static readonly byte[] Ed25519PkixPrefix = [0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00];

    private const int Ed25519KeyLength = 32;

    // Returns the client for a request. A store that the container creates gets a client from the
    // container for every request, since the clients of AddEventSourcingDb are typed HttpClients,
    // which must not be held on to, so that the handlers below them can be renewed.
    private readonly Func<IClient> _getClient;

    private readonly string _source;

    private readonly int _conflictRetries;

    // The cache of states, which is null for a store without one.
    private readonly StateCache? _states;

    private readonly bool _isHashVerificationEnabled;

    private readonly byte[]? _signatureVerificationKey;

    /// <summary>
    /// Creates a store that reads with the given client, and writes events with the given source.
    /// </summary>
    /// <param name="client">The client to read and write with.</param>
    /// <param name="source">The source of the events the store writes.</param>
    /// <param name="options">The options of the store, or <see langword="null"/> for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> or <paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> contradict each other, or hold a key that is not an Ed25519 public key in the PKIX format.</exception>
    public Store(IClient client, string source, StoreOptions? options = null)
        : this(GetClientOf(client), source, options)
    {
    }

    internal Store(Func<IClient> getClient, string source, StoreOptions? options)
    {
        ArgumentNullException.ThrowIfNull(source);

        options ??= new StoreOptions();

        if (ProblemWith(options) is { } problem)
        {
            throw new ArgumentException(problem, nameof(options));
        }

        _getClient = getClient;
        _source = source;
        _conflictRetries = options.ConflictRetries;
        _states = options.MaxCachedSubjects > 0 ? new StateCache(options.MaxCachedSubjects) : null;
        _isHashVerificationEnabled = options.IsHashVerificationEnabled;

        // The store keeps a key of its own, so that changing the array it was given changes nothing
        // about a store in use, as for every other option.
        _signatureVerificationKey = options.SignatureVerificationKey?.Clone() as byte[];
    }

    // Tells what is wrong with the options, or null if nothing is. The constructor refuses such
    // options, and so does the validation of the options of AddArchitectureKit, with the same
    // message, so that a mistake reads the same, however the store is created.
    internal static string? ProblemWith(StoreOptions options)
    {
        if (options.MaxCachedSubjects < 0)
        {
            return $"The option {nameof(StoreOptions.MaxCachedSubjects)} needs a number of subjects that is not negative, not {options.MaxCachedSubjects}.";
        }

        if (options.ConflictRetries < 0)
        {
            return $"The option {nameof(StoreOptions.ConflictRetries)} needs a number of retries that is not negative, not {options.ConflictRetries}.";
        }

        if (options.SignatureVerificationKey is { } key && !IsEd25519PublicKeyInPkixFormat(key))
        {
            return $"The option {nameof(StoreOptions.SignatureVerificationKey)} needs an Ed25519 public key in the PKIX format.";
        }

        if (options.SignatureVerificationKey is not null && !options.IsHashVerificationEnabled)
        {
            return $"The option {nameof(StoreOptions.IsHashVerificationEnabled)} cannot be turned off while the option {nameof(StoreOptions.SignatureVerificationKey)} is set, since checking a signature includes checking the hash.";
        }

        return null;
    }

    // Checks the client before the constructor chain goes on, so that a missing client is reported
    // as the argument it is, rather than on the first request.
    private static Func<IClient> GetClientOf(IClient client)
    {
        ArgumentNullException.ThrowIfNull(client);

        return () => client;
    }

    /// <summary>
    /// Reads the state of a subject exactly the way a command reads it before it is decided on. Use
    /// it for a query that needs the state of a single subject, rather than a view across many.
    /// </summary>
    /// <remarks>
    /// Only the events of the subject itself are read, not those of the subjects below it. If the
    /// read is canceled before the state is read completely, it fails with an
    /// <see cref="OperationCanceledException"/> rather than handing out part of the state.
    /// </remarks>
    /// <typeparam name="TState">The type of the state.</typeparam>
    /// <param name="state">The state to read.</param>
    /// <param name="subject">The subject to read the state of.</param>
    /// <param name="cancellationToken">The token to cancel the read with.</param>
    /// <returns>The state of the subject.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> or <paramref name="subject"/> is null.</exception>
    /// <exception cref="TransientException">Reading failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading failed, and will fail again, for example because an event has no rule.</exception>
    /// <exception cref="UnverifiedException">An event failed its verification.</exception>
    /// <exception cref="OperationCanceledException">The read was canceled.</exception>
    public Task<TState> LoadAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(subject);

        return LoadCoreAsync(state, subject, cancellationToken);
    }

    /// <summary>
    /// Reads the state of the subject of a command, lets the decider decide on it, and writes the
    /// events it decides on, under the preconditions of the command.
    /// </summary>
    /// <remarks>
    /// <para>
    /// All preconditions come from the command, which declares at least one, or
    /// <see cref="Precondition.Unconditionally"/> to write without any. <see cref="Precondition.OnStateRead"/>
    /// is filled in with the last event that was read, so that the events are only written if the
    /// state they were decided on still holds. A precondition that does not hold is reported as a
    /// <see cref="ConflictException"/>, and the caller decides what to do about it.
    /// </para>
    /// <para>
    /// An exception of the decider, such as a <see cref="DomainException"/>, passes unchanged, and
    /// nothing is written. Nor is anything written if the decider returns an event that is null, an
    /// event that the state of the decider has no rule for, since the state could not read the
    /// subject any more, or an event whose data cannot be written as JSON. The store checks all
    /// events in this order, and fails with a <see cref="PermanentException"/>.
    /// </para>
    /// <para>
    /// If the token is canceled before the write begins, nothing is written, also if it is canceled
    /// while the decider decides. Once the write has begun, the token no longer stops it: the write is
    /// finished, and its result counts, since its events may be stored whatever the caller does.
    /// </para>
    /// </remarks>
    /// <typeparam name="TCommand">The type of the command.</typeparam>
    /// <typeparam name="TState">The type of the state the command is decided on.</typeparam>
    /// <param name="decider">The decider that decides on the command.</param>
    /// <param name="command">The command.</param>
    /// <param name="cancellationToken">The token to cancel with, until the write begins.</param>
    /// <returns>The events as the database stored them, or none if the decider decided on none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="decider"/> or <paramref name="command"/> is null.</exception>
    /// <exception cref="ConflictException">A precondition did not hold.</exception>
    /// <exception cref="TransientException">Reading or writing failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">Reading or writing failed, and will fail again.</exception>
    /// <exception cref="OutcomeUnknownException">The write failed in a way that leaves open whether its events were stored.</exception>
    /// <exception cref="NotARevisionException">An ID of <see cref="Precondition.OnEventId"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the write began.</exception>
    public Task<IReadOnlyList<Event>> ExecuteAsync<TCommand, TState>(Decider<TCommand, TState> decider, TCommand command, CancellationToken cancellationToken = default)
        where TCommand : ICommand
    {
        ArgumentNullException.ThrowIfNull(decider);
        ArgumentNullException.ThrowIfNull(command);

        return ExecuteCoreAsync(decider, command, cancellationToken);
    }

    /// <summary>
    /// Writes events to one or several subjects at once, so that either all of them are written or
    /// none, under the given preconditions. Use it for what is not a decision on the state of a
    /// single subject, such as a result derived from many of them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The events are written with the source of the store, and a failure is reported as with
    /// <see cref="ExecuteAsync"/>. A write is never tried again on a conflict, since there is nothing
    /// to decide.
    /// </para>
    /// <para>
    /// Like a command, a write declares at least one precondition, or
    /// <see cref="Precondition.Unconditionally"/> to write without any. <see cref="Precondition.OnStateRead"/>
    /// has nothing to guard, since a write reads no state. That, an event without a subject or one
    /// that is null, an event whose data cannot be written as JSON, and the other mistakes that
    /// <see cref="Precondition.Check"/> refuses make the write fail with a
    /// <see cref="PermanentException"/>, without writing anything. Writing no events writes nothing,
    /// but the preconditions are checked first.
    /// </para>
    /// <para>
    /// A write knows no state, so unlike <see cref="ExecuteAsync"/>, it does not refuse an event that
    /// a state reading its subject has no rule for. Every state that reads one of the subjects needs a
    /// rule for each event type written to it.
    /// </para>
    /// </remarks>
    /// <param name="events">The events, each with the subject it is written to.</param>
    /// <param name="preconditions">The preconditions of the write.</param>
    /// <param name="cancellationToken">The token to cancel with, until the write begins.</param>
    /// <returns>The events as the database stored them.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="events"/> or <paramref name="preconditions"/> is null.</exception>
    /// <exception cref="ConflictException">A precondition did not hold.</exception>
    /// <exception cref="TransientException">Writing failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">The write cannot be honored, or writing failed, and will fail again.</exception>
    /// <exception cref="OutcomeUnknownException">The write failed in a way that leaves open whether its events were stored.</exception>
    /// <exception cref="NotARevisionException">An ID of <see cref="Precondition.OnEventId"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the write began.</exception>
    public Task<IReadOnlyList<Event>> WriteAsync(IEnumerable<EventOn> events, IEnumerable<Precondition> preconditions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(preconditions);

        return WriteEventsAsync(events, preconditions, cancellationToken);
    }

    /// <summary>
    /// Registers the schemas of events with the database. It is meant to be called on every start:
    /// for an event type the database knows already, it checks that the registered schema is the
    /// given one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A registered schema cannot change. If it differs from the given one, or if the database
    /// refuses the given one, for example because stored events of the type do not match it, the
    /// registration fails with a <see cref="PermanentException"/>. To change the shape of an event,
    /// introduce a new event type and an upcaster instead. Schemas are compared as JSON, in which the
    /// order of the properties of an object does not matter, so an event type that is given more
    /// than once with the same schema is registered once.
    /// </para>
    /// <para>
    /// If the token is canceled, the registration fails with an <see cref="OperationCanceledException"/>.
    /// A schema whose registration has begun is registered nonetheless, since the token no longer
    /// stops it, but none begins once the token is canceled.
    /// </para>
    /// </remarks>
    /// <param name="schemas">The schemas to register, such as the ones of a state (see <see cref="State{TState}.Schemas"/>).</param>
    /// <param name="cancellationToken">The token to cancel with.</param>
    /// <returns>A task that completes once every schema is registered.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="schemas"/> is null.</exception>
    /// <exception cref="TransientException">Reading or registering failed for now, and may succeed later.</exception>
    /// <exception cref="PermanentException">A schema cannot be registered, or differs from the registered one.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled.</exception>
    public Task RegisterSchemasAsync(IEnumerable<EventSchema> schemas, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(schemas);

        return RegisterSchemasCoreAsync(schemas, cancellationToken);
    }

    private static bool IsEd25519PublicKeyInPkixFormat(byte[] key) =>
        key.Length == Ed25519PkixPrefix.Length + Ed25519KeyLength && key.AsSpan().StartsWith(Ed25519PkixPrefix);

    // Moves to the next item of a read, and sorts a failure of the client into a category. Only
    // the client is guarded, so that a failure of a rule or an upcaster keeps what it is.
    private static async Task<bool> MoveNextAsync<TItem>(IAsyncEnumerator<TItem> items, string doing, CancellationToken cancellationToken)
    {
        try
        {
            return await items.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.ClassifyRead(exception, doing, cancellationToken);
        }
    }

    private async Task RegisterSchemasCoreAsync(IEnumerable<EventSchema> schemas, CancellationToken cancellationToken)
    {
        var given = CollectSchemas(schemas);
        var registered = await ReadRegisteredSchemasAsync(cancellationToken).ConfigureAwait(false);

        foreach (var (eventType, schema) in given)
        {
            if (!registered.TryGetValue(eventType, out var current))
            {
                var refusal = await RegisterSchemaAsync(eventType, schema, cancellationToken).ConfigureAwait(false);
                if (refusal is null)
                {
                    continue;
                }

                // Either another instance has registered the schema in the meantime, or the
                // database refused it, for example because stored events of the type do not match
                // it. Only the registered schemas tell the two apart.
                registered = await ReadRegisteredSchemasAsync(cancellationToken).ConfigureAwait(false);
                if (!registered.TryGetValue(eventType, out current))
                {
                    throw DatabaseFailures.SchemaRefused(eventType, refusal);
                }
            }

            if (!JsonElement.DeepEquals(schema, current))
            {
                throw new PermanentException(
                    $"The schema of the event type {Quoted.Of(eventType)} differs from the registered one, which cannot change; introduce a new event type and an upcaster instead.");
            }
        }
    }

    // Checks the given schemas, and leaves out event types that appear more than once with the same
    // schema. Each schema is turned into a JsonElement right away, which compares as JSON, and which
    // nothing changes afterwards, unlike the JsonObject of the caller.
    private static List<(string EventType, JsonElement Schema)> CollectSchemas(IEnumerable<EventSchema> schemas)
    {
        var collected = new List<(string EventType, JsonElement Schema)>();
        var seen = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        var index = 0;
        foreach (var schema in schemas)
        {
            if (schema is null)
            {
                throw new PermanentException($"The schema at index {index} is null.");
            }

            if (schema.EventType is null)
            {
                throw new PermanentException($"The schema at index {index} has no event type.");
            }

            if (schema.Schema is null)
            {
                throw new PermanentException($"The event type {Quoted.Of(schema.EventType)} has no schema.");
            }

            var element = JsonSerializer.SerializeToElement(schema.Schema);
            if (seen.TryGetValue(schema.EventType, out var earlier))
            {
                if (!JsonElement.DeepEquals(earlier, element))
                {
                    throw new PermanentException($"The event type {Quoted.Of(schema.EventType)} has two different schemas.");
                }
            }
            else
            {
                seen.Add(schema.EventType, element);
                collected.Add((schema.EventType, element));
            }

            index++;
        }

        return collected;
    }

    // Reads the schemas the database holds, by event type. It reads all event types to the end, and
    // deliberately does not ask for a single one: after reading a single event type that further
    // event types follow, EventSourcingDB 1.2.0 stops answering writes.
    private async Task<Dictionary<string, JsonElement>> ReadRegisteredSchemasAsync(CancellationToken cancellationToken)
    {
        const string doing = "reading the registered schemas";
        var registered = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        var eventTypes = _getClient().ReadEventTypesAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (eventTypes.ConfigureAwait(false))
        {
            while (await MoveNextAsync(eventTypes, doing, cancellationToken).ConfigureAwait(false))
            {
                if (eventTypes.Current.Schema is { } schema)
                {
                    registered[eventTypes.Current.Type] = schema;
                }
            }
        }

        return registered;
    }

    // Registers the schema of an event type, and returns null once it is registered, or the refusal
    // of the database if it refused the schema in a way that only the registered schemas explain
    // (see DatabaseFailures.IsSchemaConflict). Any other failure is sorted into a category. The
    // client gets no token, so that a registration that has begun is finished: whether it
    // succeeded, only the answer tells. A failure that leaves its outcome open is sorted like any
    // other, since registering again checks what is registered.
    private async Task<Exception?> RegisterSchemaAsync(string eventType, JsonElement schema, CancellationToken cancellationToken)
    {
        var doing = $"registering the schema of the event type {Quoted.Of(eventType)}";

        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        try
        {
            await _getClient().RegisterEventSchemaAsync(eventType, schema, CancellationToken.None).ConfigureAwait(false);

            return null;
        }
        catch (Exception exception) when (DatabaseFailures.IsSchemaConflict(exception))
        {
            return exception;
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.Classify(exception, doing);
        }
    }

    private async Task<IReadOnlyList<Event>> ExecuteCoreAsync<TCommand, TState>(Decider<TCommand, TState> decider, TCommand command, CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        var declared = Precondition.CheckedOf(command);
        var subject = command.Subject ?? throw new PermanentException($"The command '{TypeNames.Of(command.GetType())}' has a subject that is null.");

        // Only a conflict on the state that was read can be resolved by reading it anew, so a
        // command that does not check it is never decided again (see StoreOptions.ConflictRetries).
        var retries = declared.Any(precondition => precondition.IsOnStateRead) ? _conflictRetries : 0;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ExecuteOnceAsync(decider, command, subject, declared, cancellationToken).ConfigureAwait(false);
            }
            catch (ConflictException conflict) when (attempt < retries && !cancellationToken.IsCancellationRequested && !IsOnAnotherPrecondition(conflict, declared))
            {
                // The state has moved on, so the command is decided again on the new state.
            }
        }
    }

    // Tells whether the database names a precondition other than OnStateRead as the one that did
    // not hold, which deciding again cannot change.
    private static bool IsOnAnotherPrecondition(ConflictException conflict, IReadOnlyList<Precondition> declared) =>
        Precondition.Violated(conflict, declared) is { IsOnStateRead: false };

    private async Task<IReadOnlyList<Event>> ExecuteOnceAsync<TCommand, TState>(
        Decider<TCommand, TState> decider,
        TCommand command,
        string subject,
        IReadOnlyList<Precondition> declared,
        CancellationToken cancellationToken)
        where TCommand : ICommand
    {
        var (state, lastEventId) = await FoldAsync(decider.State, subject, cancellationToken).ConfigureAwait(false);
        var events = await decider.DecideAsync(command, state, cancellationToken).ConfigureAwait(false);

        // A decide function of a caller without nullable reference types may return null, which
        // decides on no events, as an empty list does.
        if (events is null || events.Count == 0)
        {
            return [];
        }

        var candidates = CandidatesFor(subject, events, decider.State);
        var doing = $"writing to the subject {Quoted.Of(subject)}";

        // The token no longer stops a write that has begun (see WriteCoreAsync), so a token that was
        // canceled by now, for example while deciding, must not lead to a write.
        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        return await WriteCoreAsync(candidates, Precondition.Resolve(subject, declared, lastEventId), doing).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Event>> WriteEventsAsync(IEnumerable<EventOn> events, IEnumerable<Precondition> preconditions, CancellationToken cancellationToken)
    {
        var resolved = Precondition.ResolveForWrite(preconditions);

        var eventsOn = events.ToArray();
        if (eventsOn.Length == 0)
        {
            return [];
        }

        var candidates = new List<EventCandidate>(eventsOn.Length);
        for (var index = 0; index < eventsOn.Length; index++)
        {
            if (eventsOn[index] is not { Subject: { Length: > 0 } subject, Event: { } @event })
            {
                throw new PermanentException($"The event at index {index} of a write needs a subject and an event.");
            }

            candidates.Add(CandidateFor(subject, EventTypes.Of(@event), @event));
        }

        // A single event is named like the write of a command, several by the first of them. The
        // phrase ends with a comma then, since every message continues it with a verb.
        var doing = eventsOn.Length == 1
            ? $"writing to the subject {Quoted.Of(eventsOn[0].Subject)}"
            : $"writing {eventsOn.Length} events, the first one to the subject {Quoted.Of(eventsOn[0].Subject)},";

        // The token no longer stops a write that has begun (see WriteCoreAsync), so a token that was
        // canceled by now must not lead to a write.
        if (cancellationToken.IsCancellationRequested)
        {
            throw DatabaseFailures.Canceled(doing, cancellationToken);
        }

        return await WriteCoreAsync(candidates, resolved, doing).ConfigureAwait(false);
    }

    // Turns the events a decider returned into what the client writes. An event that is null can
    // neither be checked nor written, and an event the state has no rule for would leave a subject
    // the state cannot read any more, so then none of the events is written, and neither if the
    // data of one of them cannot be written as JSON. All events are checked for null first, then
    // all of them for a rule, and they are encoded last.
    private List<EventCandidate> CandidatesFor<TState>(string subject, IReadOnlyList<IEvent> events, State<TState> state)
    {
        for (var index = 0; index < events.Count; index++)
        {
            if (events[index] is null)
            {
                throw new PermanentException($"Refusing to write to the subject {Quoted.Of(subject)}, since the event at index {index} that the decider returned is null.");
            }
        }

        var eventTypes = new List<string>(events.Count);
        foreach (var @event in events)
        {
            var eventType = EventTypes.Of(@event);
            if (!state.HasRule(eventType))
            {
                throw new PermanentException(
                    $"Refusing to write an event of the type {Quoted.Of(eventType)} to the subject {Quoted.Of(subject)}, since the state of the decider has no rule for it and could not read the subject any more.");
            }

            eventTypes.Add(eventType);
        }

        var candidates = new List<EventCandidate>(events.Count);
        for (var index = 0; index < events.Count; index++)
        {
            candidates.Add(CandidateFor(subject, eventTypes[index], events[index]));
        }

        return candidates;
    }

    // Turns an event into what the client writes, with the source of the store, and with its data
    // written as JSON already. The client would write the data itself, but it reports data it
    // cannot write like a database it cannot reach, which counts as transient, although trying
    // again never helps. Handed over as a JsonElement, the data reaches the database exactly as the
    // kit writes it.
    private EventCandidate CandidateFor(string subject, string eventType, IEvent @event)
    {
        JsonElement data;
        try
        {
            data = JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options);
        }
        catch (Exception exception)
        {
            throw new PermanentException(
                $"Refusing to write an event of the type {Quoted.Of(eventType)} to the subject {Quoted.Of(subject)}, since its data cannot be written as JSON.",
                exception);
        }

        return new EventCandidate(_source, subject, eventType, data);
    }

    // Writes the candidates under the given preconditions, and returns them as the database stored
    // them. The client gets no token, so that a write that has begun is finished, whatever happens
    // to the token of the caller: the events may be stored anyway, and only the answer tells. What
    // bounds the wait for the answer is the stall timeout of the client, which ends the request once
    // the database stops answering.
    private async Task<IReadOnlyList<Event>> WriteCoreAsync(IReadOnlyList<EventCandidate> candidates, IReadOnlyList<DatabasePrecondition> preconditions, string doing)
    {
        try
        {
            return await _getClient().WriteEventsAsync(candidates, preconditions, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            throw DatabaseFailures.ClassifyWrite(exception, doing);
        }
    }

    private async Task<TState> LoadCoreAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken)
    {
        var (current, _) = await FoldAsync(state, subject, cancellationToken).ConfigureAwait(false);

        return current;
    }

    // Reads the events of the subject and folds them into the state as it goes, starting from a
    // copy of the initial value. Events are not collected, so even long streams need constant
    // memory only. It also returns the ID of the last event the state was built from, which is
    // null for a subject without events.
    private async Task<(TState State, string? LastEventId)> FoldAsync<TState>(State<TState> state, string subject, CancellationToken cancellationToken)
    {
        // The copy is taken before reading, so that a state whose initial value would be changed by
        // its rules fails before anything is read.
        var current = state.CopyOfInitial();
        string? lastEventId = null;

        (StateCache Cache, StateShape Shape)? caching = state.IsCopyable && _states is { } states ? (states, state.Shape()) : null;
        Bound? lowerBound = null;

        // With a cached state, the read continues from it, and reads only the events after the one
        // it was built from.
        if (caching is var (cache, shape) && cache.TryGet<TState>(subject, out var cached))
        {
            if (!cached.Shape.IsAlike(shape))
            {
                throw new PermanentException(
                    $"Two different states of the type {Quoted.Of(TypeNames.Of(typeof(TState)))} read the subject {Quoted.Of(subject)}; give them different types to cache them.");
            }

            current = state.CopyOf(cached.State);
            lastEventId = cached.LastEventId;
            lowerBound = new Bound(cached.LastEventId, BoundType.Exclusive);
        }

        var options = new ReadEventsOptions(
            Recursive: false,
            LowerBound: lowerBound,
            FromLatestEvent: lowerBound is null && state.FromLatestEventType is { } eventType
                ? new ReadFromLatestEvent(subject, eventType, ReadIfEventIsMissing.ReadEverything)
                : null);
        var doing = $"reading the subject {Quoted.Of(subject)}";

        var events = _getClient().ReadEventsAsync(subject, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (events.ConfigureAwait(false))
        {
            while (await MoveNextAsync(events, doing, cancellationToken).ConfigureAwait(false))
            {
                var @event = events.Current;

                Verify(@event);
                current = state.ApplyStored(current, @event, subject);
                lastEventId = @event.Id;
            }
        }

        // The cache gets a copy, so that the caller cannot change what the cache holds.
        if (caching is var (cacheToPut, shapeToPut) && lastEventId is not null)
        {
            cacheToPut.Put(subject, shapeToPut, state.CopyOf(current), lastEventId);
        }

        return (current, lastEventId);
    }

    // Checks an event the store has read: its signature, which includes its hash, if the store has
    // a key, and otherwise its hash, unless that is turned off. It has to run on the event as it
    // is stored, before any upcaster changes it.
    private void Verify(Event @event)
    {
        try
        {
            if (_signatureVerificationKey is not null)
            {
                @event.VerifySignature(_signatureVerificationKey);
            }
            else if (_isHashVerificationEnabled)
            {
                @event.VerifyHash();
            }
        }
        catch (Exception exception)
        {
            throw new UnverifiedException($"The event {Quoted.Of(@event.Id)} on the subject {Quoted.Of(@event.Subject)} could not be verified.", exception);
        }
    }
}
