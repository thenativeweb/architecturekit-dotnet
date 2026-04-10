namespace Pulse.Observing;

/// <summary>
///   Continuously observes the event store, dispatches incoming events to the
///   registered projectors, and persists a checkpoint after each successful
///   reduce so that observation can resume from the last processed event.
/// </summary>
public interface IEventStoreObserver
{
    /// <summary>
    ///   The recorded history of observer state transitions, in FIFO order.
    ///   The last entry reflects the current state.
    /// </summary>
    public IReadOnlyCollection<ObserverState> States { get; }

    /// <summary>
    ///   Fires on every state transition, including retries, completion and
    ///   graceful stop. Subscribers should handle all concrete
    ///   <see cref="ObserverState"/> subtypes they care about.
    /// </summary>
    public event Action<ObserverState>? StateChanged;

    /// <summary>
    ///   Starts observing the event store from the last persisted checkpoint.
    ///   Idempotent: if the observer is already in the observing state, the
    ///   call is a no-op. The given <paramref name="cancellationToken"/> guards
    ///   the synchronous setup phase (checkpoint load and initial wiring); the
    ///   running worker is driven by the observer's own lifecycle and is only
    ///   stopped by <see cref="Stop"/>.
    /// </summary>
    public Task Start(CancellationToken cancellationToken);

    /// <summary>
    ///   Stops the observer worker and awaits its completion. Safe to call if
    ///   the observer is not currently observing; in that case the call is a
    ///   no-op.
    /// </summary>
    public Task Stop(CancellationToken cancellationToken);
}
