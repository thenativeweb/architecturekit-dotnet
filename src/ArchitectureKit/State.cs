using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// The state a command decides on, together with the rules that build it from events.
/// </summary>
/// <remarks>
/// <para>
/// It is deliberately not called a projection: a projection builds a read model for the query
/// side, whereas this is the write side, holding just enough state for a decision.
/// </para>
/// <para>
/// Every read starts from a copy of the initial value, so that a rule never changes what the next
/// read starts from. A copy of a value of an immutable type is the value itself, which shares
/// nothing that could be changed: values, strings, and enums, structs whose fields are of such
/// types, classes and records whose fields are all readonly and of such types, as positional
/// parameters and init accessors make them, and the immutable and frozen collections of .NET with
/// elements of such types. An initial value whose other parts are all null, or empty arrays, shares
/// nothing either. Any other initial value needs <see cref="Clone"/>; without it, every read fails
/// with a <see cref="PermanentException"/>, rather than let a rule change the initial value.
/// </para>
/// <para>
/// Build a state once, before the first read, and share it: reading does not change it.
/// </para>
/// </remarks>
/// <typeparam name="TState">The type of the state.</typeparam>
public sealed class State<TState>
{
    private readonly TState _initial;

    private readonly Lazy<bool> _sharesInitial;

    private readonly Dictionary<string, Func<TState, JsonNode, TState>> _rules = [];

    private readonly HashSet<string> _ignored = [];

    private readonly List<EventSchema> _schemas = [];

    private Upcasters? _upcasters;

    private string? _fromLatest;

    private Func<TState, TState>? _clone;

    /// <summary>
    /// Initializes a state that starts out as the given initial value.
    /// </summary>
    /// <param name="initial">The value every read starts from.</param>
    public State(TState initial)
    {
        _initial = initial;

        // Whether the initial value shares data is found by reflection and does not change, so it
        // is found once, at the first read.
        _sharesInitial = new Lazy<bool>(() => Immutability.SharesData(_initial));
    }

    /// <summary>
    /// Gets the schemas of all events the state has a rule for, in the order of the rules, for
    /// their registration with the database. They belong to the caller.
    /// </summary>
    public IReadOnlyList<EventSchema> Schemas =>
        _schemas.Select(schema => schema with { Schema = (JsonObject)schema.Schema.DeepClone() }).ToArray();

    // The event type the state starts from the latest event of, which the store asks the database
    // to start reading from.
    internal string? FromLatestEventType => _fromLatest;

    private string Name => TypeNames.Of(typeof(TState));

    /// <summary>
    /// Defines how an event of the type <typeparamref name="TEvent"/> advances the state.
    /// </summary>
    /// <remarks>
    /// Registering the same event type twice is a programming error, which would otherwise replace
    /// a rule without notice, and so is an event type whose schema cannot be derived.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="evolve">The rule, which returns the state after the event.</param>
    /// <returns>The state itself, so that it can be built in a chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="evolve"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The event type already has a rule, or its schema cannot be derived.</exception>
    public State<TState> Evolve<TEvent>(Func<TState, TEvent, TState> evolve) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(evolve);

        var eventType = TEvent.EventType;
        AddRule<TEvent>(eventType, (state, data) => evolve(state, Read<TEvent>(eventType, data)));

        return this;
    }

    /// <summary>
    /// Lets the state take events of the type <typeparamref name="TEvent"/> without changing, for an
    /// event that belongs to the subject but matters for no decision, such as one that only records
    /// what happened.
    /// </summary>
    /// <remarks>
    /// It says so, where a rule that returns the state unchanged would need a comment. Without
    /// either, reading such an event fails, since an event type without a rule usually points to a
    /// missing rule or a wrong subject. The data of an ignored event is not read. Its schema is
    /// still part of <see cref="Schemas"/>, since the event is still written to the subject.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <returns>The state itself, so that it can be built in a chain.</returns>
    /// <exception cref="InvalidOperationException">The event type already has a rule, or its schema cannot be derived.</exception>
    public State<TState> Ignore<TEvent>() where TEvent : IEvent<TEvent>
    {
        var eventType = TEvent.EventType;
        AddRule<TEvent>(eventType, (state, _) => state);
        _ignored.Add(eventType);

        return this;
    }

    /// <summary>
    /// Builds the state from the latest event of the type <typeparamref name="TEvent"/> in a subject
    /// onwards, instead of from the first event, so that deciding on a long subject does not read
    /// all of it again every time. If the subject has no event of that type, the state is built from
    /// the first event, as usual.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This yields the right state only if the rule for <typeparamref name="TEvent"/> does not
    /// depend on the state before it, that is, if an event of that type carries everything the
    /// state needs from the events before it. <see cref="Replay"/> and <see cref="ReplayStored"/>
    /// start from the same event, so a test of a decider sees exactly what the store sees.
    /// </para>
    /// <para>
    /// The database looks for the type under which the event is stored. If
    /// <typeparamref name="TEvent"/> is the result of an upcaster, stored events of the older type
    /// are not found, and the state is built from the first event.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <returns>The state itself, so that it can be built in a chain.</returns>
    /// <exception cref="InvalidOperationException">The event type has no <see cref="Evolve"/> rule, or the state already starts from the latest event of a type.</exception>
    public State<TState> FromLatest<TEvent>() where TEvent : IEvent<TEvent>
    {
        var eventType = TEvent.EventType;

        if (!_rules.ContainsKey(eventType) || _ignored.Contains(eventType))
        {
            throw new InvalidOperationException($"The event type {Quoted.Of(eventType)} has no Evolve rule on this state.");
        }

        if (_fromLatest is not null)
        {
            throw new InvalidOperationException($"This state already starts from the latest event of the type {Quoted.Of(_fromLatest)}.");
        }

        _fromLatest = eventType;

        return this;
    }

    /// <summary>
    /// Runs the stored events through the given set of upcasters before any rule sees them, so that
    /// events of an older type arrive in their current shape.
    /// </summary>
    /// <param name="upcasters">The set of upcasters, which is shared by every state and every projection that reads the same events.</param>
    /// <returns>The state itself, so that it can be built in a chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="upcasters"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The state already has a set of upcasters.</exception>
    public State<TState> UpcastWith(Upcasters upcasters)
    {
        ArgumentNullException.ThrowIfNull(upcasters);

        if (_upcasters is not null)
        {
            throw new InvalidOperationException("This state already has a set of upcasters.");
        }

        _upcasters = upcasters;

        return this;
    }

    /// <summary>
    /// Lets the state be copied, although it can hold data that can be changed, such as a list. The
    /// function must return a copy that shares no such data with the original, so that changing one
    /// of them never changes the other.
    /// </summary>
    /// <remarks>
    /// The function copies the initial value at the start of every read, lets <see cref="Step"/>
    /// and <see cref="StepStored"/> leave the given state unchanged, and lets a store with a state
    /// cache cache the state. A state of an immutable type needs none (see <see cref="State{TState}"/>).
    /// </remarks>
    /// <param name="clone">The function that copies a state.</param>
    /// <returns>The state itself, so that it can be built in a chain.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clone"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The state already has a Clone function.</exception>
    public State<TState> Clone(Func<TState, TState> clone)
    {
        ArgumentNullException.ThrowIfNull(clone);

        if (_clone is not null)
        {
            throw new InvalidOperationException("This state already has a Clone function.");
        }

        _clone = clone;

        return this;
    }

    /// <summary>
    /// Tells whether the state has a rule for an event type, an <see cref="Evolve"/> rule or
    /// <see cref="Ignore"/>, so that it can read events of that type.
    /// </summary>
    /// <remarks>
    /// Upcasters play no part, since a decider returns events of current types: an older type that
    /// only an upcaster knows has no rule.
    /// </remarks>
    /// <param name="eventType">The event type.</param>
    /// <returns>Whether the state has a rule for the event type.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventType"/> is null.</exception>
    public bool HasRule(string eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);

        return _rules.ContainsKey(eventType);
    }

    /// <summary>
    /// Folds events into the state, starting from the initial value. It is meant for tests, where
    /// the history is at hand as events.
    /// </summary>
    /// <remarks>
    /// Every event is written as JSON and read back by its rule, as an event that is stored would
    /// be, so that the state is exactly what the store reads.
    /// </remarks>
    /// <param name="history">The events, in the order they happened.</param>
    /// <returns>The state after the events.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="history"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="history"/> holds an event that is null.</exception>
    /// <exception cref="PermanentException">An event has no rule, or its data cannot be written or read, or the initial value needs a Clone function.</exception>
    public TState Replay(params IEnumerable<IEvent> history)
    {
        var events = Checked(history).Select(@event => (EventType: EventTypes.Of(@event), Event: @event)).ToArray();

        var current = CopyOfInitial();
        foreach (var (eventType, @event) in events[FromLatestIndex(events.Select(@event => @event.EventType))..])
        {
            current = Apply(current, eventType, Write(eventType, @event));
        }

        return current;
    }

    /// <summary>
    /// Folds stored events into the state, starting from the initial value, and runs the upcasters
    /// on the way, exactly as reading from the database does. It is meant for tests of upcasters,
    /// which need the stored shape of an older version.
    /// </summary>
    /// <param name="history">The stored events, in the order they were stored.</param>
    /// <returns>The state after the events.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="history"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="history"/> holds an event that is null.</exception>
    /// <exception cref="PermanentException">An event has no rule, or its data cannot be read, or an upcaster fails, or the initial value needs a Clone function.</exception>
    public TState ReplayStored(params IEnumerable<Event> history)
    {
        var events = Checked(history);

        var current = CopyOfInitial();
        foreach (var stored in events[FromLatestIndex(events.Select(@event => @event.Type))..])
        {
            current = ApplyStored(current, stored);
        }

        return current;
    }

    /// <summary>
    /// Advances a state by a single event, by the same rules as <see cref="Replay"/>. It starts from
    /// the given state instead of the initial value, and leaves that unchanged, so that the state
    /// before and after the event are both at hand, for example for a history that tells what an
    /// event changed.
    /// </summary>
    /// <remarks>
    /// So that the given state stays unchanged, a state that can hold data that can be changed
    /// needs <see cref="Clone"/>; without it, stepping fails with a
    /// <see cref="PermanentException"/>. A state of an immutable type needs none.
    /// </remarks>
    /// <param name="current">The state before the event.</param>
    /// <param name="event">The event.</param>
    /// <returns>The state after the event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="PermanentException">The event has no rule, or its data cannot be written or read, or the state needs a Clone function.</exception>
    public TState Step(TState current, IEvent @event)
    {
        ArgumentNullException.ThrowIfNull(@event);

        var eventType = EventTypes.Of(@event);

        return Apply(CopyOfCurrent(current), eventType, Write(eventType, @event));
    }

    /// <summary>
    /// Advances a state by a single stored event, and runs the upcasters on the way, exactly as
    /// reading from the database does. If the upcasters turn the event into several, all of them
    /// are applied. Otherwise, it works like <see cref="Step"/>.
    /// </summary>
    /// <param name="current">The state before the event.</param>
    /// <param name="event">The stored event.</param>
    /// <returns>The state after the event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="PermanentException">An event has no rule, or its data cannot be read, or an upcaster fails, or the state needs a Clone function.</exception>
    public TState StepStored(TState current, Event @event)
    {
        ArgumentNullException.ThrowIfNull(@event);

        return ApplyStored(CopyOfCurrent(current), @event);
    }

    // Checks the history that Replay or ReplayStored is given, whose parameters share their name.
    private static T[] Checked<T>(IEnumerable<T> history) where T : class
    {
        ArgumentNullException.ThrowIfNull(history);

        var events = history.ToArray();
        if (events.Any(@event => @event is null))
        {
            throw new ArgumentException("The history holds an event that is null.", nameof(history));
        }

        return events;
    }

    private static TEvent Read<TEvent>(string eventType, JsonNode data)
    {
        try
        {
            return data.Deserialize<TEvent>(JsonFormat.Options) ?? throw new JsonException("The data is null.");
        }
        catch (Exception exception)
        {
            throw new PermanentException($"The data of an event of the type {Quoted.Of(eventType)} cannot be read.", exception) { HasForeignCause = true };
        }
    }

    private static JsonNode Write(string eventType, IEvent @event)
    {
        try
        {
            return JsonSerializer.SerializeToNode(@event, @event.GetType(), JsonFormat.Options) ?? throw new JsonException("The data is null.");
        }
        catch (Exception exception)
        {
            throw new PermanentException($"The data of an event of the type {Quoted.Of(eventType)} cannot be written as JSON.", exception) { HasForeignCause = true };
        }
    }

    private void AddRule<TEvent>(string eventType, Func<TState, JsonNode, TState> rule) where TEvent : IEvent<TEvent>
    {
        if (_rules.ContainsKey(eventType))
        {
            throw new InvalidOperationException($"The event type {Quoted.Of(eventType)} already has a rule on this state.");
        }

        // The schema is derived before the rule is added, so that a state is left unchanged by an
        // event type whose schema cannot be derived.
        var schema = EventSchema.Of<TEvent>();

        _rules.Add(eventType, rule);
        _schemas.Add(schema);
    }

    // Returns the index of the event to start from: the latest one of the type the state starts
    // from, or the first one, if the state starts from none, or if there is no event of the type.
    private int FromLatestIndex(IEnumerable<string> eventTypes)
    {
        if (_fromLatest is null)
        {
            return 0;
        }

        var index = eventTypes.ToList().LastIndexOf(_fromLatest);

        return Math.Max(index, 0);
    }

    // The store names the subject it reads, since an event without a rule in the stream of a
    // subject points to a wrong subject as often as to a missing rule.
    private TState Apply(TState current, string eventType, JsonNode data, string? subject = null)
    {
        if (!_rules.TryGetValue(eventType, out var rule))
        {
            throw new PermanentException(subject is null
                ? $"The state '{Name}' has no rule for the event type {Quoted.Of(eventType)}."
                : $"The state '{Name}' has no rule for the event type {Quoted.Of(eventType)} on the subject {Quoted.Of(subject)}.");
        }

        return rule(current, data);
    }

    // Applies a stored event after running the upcasters on it. The store hands over the subject
    // it reads (see Apply).
    internal TState ApplyStored(TState current, Event stored, string? subject = null)
    {
        var @event = UpcastEvent.FromStored(stored);
        var upcasted = _upcasters?.Apply(@event) ?? [@event];

        foreach (var next in upcasted)
        {
            current = Apply(current, next.Type, next.Data, subject);
        }

        return current;
    }

    // Tells whether a store with a state cache may cache the state, which it does only for a state
    // whose copies share nothing that could be changed: one of an immutable type, or one with a
    // Clone function.
    internal bool IsCopyable => Immutability.IsImmutable(typeof(TState)) || _clone is not null;

    internal TState CopyOf(TState state) => _clone is null ? state : _clone(state);

    // Describes how the state is built, for the state cache (see StateShape).
    internal StateShape Shape() => new(
        this,
        CopyOf(_initial),
        [.. _rules.Keys.Order(StringComparer.Ordinal)],
        [.. _ignored.Order(StringComparer.Ordinal)],
        [.. (_upcasters?.EventTypes ?? []).Order(StringComparer.Ordinal)],
        _fromLatest);

    // Returns a copy of the initial value that shares no data with it, for a read to start from. An
    // initial value that shares data with its copies needs a Clone function, since a rule would
    // otherwise change the initial value of every later read.
    internal TState CopyOfInitial()
    {
        if (_sharesInitial.Value && _clone is null)
        {
            throw new PermanentException(
                $"The initial value of the state '{Name}' holds data that can be changed, so the state needs a Clone function to start every read from a copy of it.");
        }

        return CopyOf(_initial);
    }

    private TState CopyOfCurrent(TState current)
    {
        if (!Immutability.IsImmutable(typeof(TState)) && _clone is null)
        {
            throw new PermanentException(
                $"The state '{Name}' can hold data that can be changed, so it needs a Clone function to be stepped without changing the given state.");
        }

        return CopyOf(current);
    }
}
