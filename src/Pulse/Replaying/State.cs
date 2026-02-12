namespace Pulse.Replaying;

/// <summary>
///   Marks write-side state that is rebuilt from the event store by replaying events.
/// </summary>
public abstract record State<TId> : Unique<TId>
{
    /// <summary>
    ///   Metadata of the last replayed event.
    /// </summary>
    public Event Event { get; init; } = null!;
}
