namespace Pulse.Replaying;

/// <summary>
///   Marks state that is rebuilt from the event store by replaying events.
/// </summary>
public abstract record State<TId>
{
    public TId Id { get; init; } = default!;
}
