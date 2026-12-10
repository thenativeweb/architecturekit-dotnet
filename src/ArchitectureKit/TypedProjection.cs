using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// A projection that hands every event to the handler registered for its type, with its data
/// decoded, in an envelope with its metadata. It is the counterpart of <see cref="State{TState}"/>
/// for reading: the event type is taken from the type of the event, so that it is written exactly
/// once, on the event.
/// </summary>
/// <remarks>
/// <para>
/// Events without a handler are skipped, since a projection usually reads far more events than
/// it cares about. A projection that has to see every event, such as one that logs them,
/// implements <see cref="IProjection"/> directly instead.
/// </para>
/// <para>
/// It keeps no checkpoint, so it is rebuilt from the first event every time it starts. To make it
/// resumable or transactional, hold it in a class that keeps the checkpoint, and hand the events
/// on to it.
/// </para>
/// </remarks>
public sealed class TypedProjection : IProjection
{
    private readonly Dictionary<string, Func<Event, UpcastEvent, int, CancellationToken, Task>> _handlers = new(StringComparer.Ordinal);

    private Upcasters? _upcasters;

    /// <summary>
    /// Registers the handler for the events of the given type.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="handle">The handler, which must not be asynchronous; for an asynchronous one, use an overload whose handler returns a task.</param>
    /// <returns>The projection, so that handlers can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="handle"/> is asynchronous.</exception>
    /// <exception cref="InvalidOperationException">The event type already has a handler.</exception>
    public TypedProjection On<TEvent>(Action<Envelope<TEvent>> handle) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(handle);

        // An asynchronous handler is async void here, whose task nobody waits for, so that the
        // projection would go on before the handler is done, and lose what it throws. The compiler
        // marks such a handler with this attribute. An asynchronous lambda binds to an overload
        // whose handler returns a task, so only an async void method, or a lambda that is typed as
        // an action, gets here, which returning a task instead fixes.
        if (handle.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false))
        {
            throw new ArgumentException(
                $"The handler for the event type {Quoted.Of(TEvent.EventType)} is asynchronous, but this overload does not wait for it; make it return a task instead.",
                nameof(handle));
        }

        return Add<TEvent>((envelope, _) =>
        {
            handle(envelope);

            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Registers the asynchronous handler for the events of the given type, without the token with
    /// which the projection is stopped.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="handle">The handler. To stop it together with the projection, use the overload that takes a <see cref="CancellationToken"/>.</param>
    /// <returns>The projection, so that handlers can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The event type already has a handler.</exception>
    public TypedProjection On<TEvent>(Func<Envelope<TEvent>, Task> handle) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(handle);

        // Without this overload, a lambda that returns a task without being asynchronous, such as
        // envelope => SaveAsync(envelope), would bind to the synchronous one, which drops the task.
        return Add<TEvent>((envelope, _) => handle(envelope));
    }

    /// <summary>
    /// Registers the asynchronous handler for the events of the given type.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="handle">The handler, which is handed the token with which the projection is stopped.</param>
    /// <returns>The projection, so that handlers can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handle"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The event type already has a handler.</exception>
    public TypedProjection On<TEvent>(Func<Envelope<TEvent>, CancellationToken, Task> handle) where TEvent : IEvent<TEvent>
    {
        ArgumentNullException.ThrowIfNull(handle);

        return Add(handle);
    }

    /// <summary>
    /// Runs the stored events through the given set of upcasters before any handler sees them, so
    /// that the projection sees the same events as every state that uses the same set.
    /// </summary>
    /// <param name="upcasters">The set of upcasters, which is shared by every state and every projection that reads the same events.</param>
    /// <returns>The projection, so that calls can be chained.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="upcasters"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The projection already has a set of upcasters.</exception>
    public TypedProjection UpcastWith(Upcasters upcasters)
    {
        ArgumentNullException.ThrowIfNull(upcasters);

        if (_upcasters is not null)
        {
            throw new InvalidOperationException("This projection already has a set of upcasters.");
        }

        _upcasters = upcasters;

        return this;
    }

    /// <summary>
    /// Runs the event through the upcasters, and hands every event they return to the handler of
    /// its type, in an envelope with its part (see <see cref="Envelope{TEvent}.Part"/>).
    /// </summary>
    /// <param name="event">The event, as it is stored.</param>
    /// <param name="cancellationToken">The token with which the projection is stopped, which an asynchronous handler is handed.</param>
    /// <returns>A task that completes once every handler is done.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="event"/> is null.</exception>
    /// <exception cref="PermanentException">An upcaster failed, or the data of an event cannot be read, or its ID is not a revision.</exception>
    public async Task ApplyAsync(Event @event, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);

        // Without upcasters, an event without a handler is skipped before its data is read into a
        // tree for them.
        if (_upcasters is null && !_handlers.ContainsKey(@event.Type))
        {
            return;
        }

        var stored = UpcastEvent.FromStored(@event);
        var upcasted = _upcasters?.Apply(stored) ?? [stored];

        for (var part = 0; part < upcasted.Count; part++)
        {
            if (_handlers.TryGetValue(upcasted[part].Type, out var handle))
            {
                await handle(@event, upcasted[part], part, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private TypedProjection Add<TEvent>(Func<Envelope<TEvent>, CancellationToken, Task> handle) where TEvent : IEvent<TEvent>
    {
        var eventType = TEvent.EventType;

        // Registering a type twice would silently replace a handler otherwise.
        if (_handlers.ContainsKey(eventType))
        {
            throw new InvalidOperationException($"The event type {Quoted.Of(eventType)} already has a handler on this projection.");
        }

        _handlers[eventType] = (stored, upcasted, part, cancellationToken) =>
            handle(Envelope.DecodeUpcasted<TEvent>(stored, upcasted, part), cancellationToken);

        return this;
    }
}
