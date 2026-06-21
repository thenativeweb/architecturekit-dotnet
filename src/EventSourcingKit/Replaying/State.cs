namespace EventSourcingKit.Replaying;

/// <summary>
///   Marks state that belongs to a specific event stream, identified with an id.
/// </summary>
public abstract record State<TId> : State, IUnique<TId>
{
    public required TId Id { get; init; } = default!;
}

/// <summary>
///   Marks write-side state that is rebuilt from the event store by replaying events.
/// </summary>
public abstract record State
{
    /// <summary>
    ///   Metadata of the last replayed event.
    /// </summary>
    public Event Event { get; init; } = null!;
}
