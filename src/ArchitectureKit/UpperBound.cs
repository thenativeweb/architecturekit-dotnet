using System;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Where a read ends (see <see cref="ReadOptions.UpperBound"/>).
/// </summary>
/// <remarks>
/// IDs ascend across all subjects, so the event of a bound does not have to be one of the subjects
/// that are read. The IDs are checked when the read is, by <see cref="ReadOptions.Check"/>, rather
/// than here, so that a bound may hold an ID that a caller handed over, and the read refuses it.
/// </remarks>
public sealed record UpperBound
{
    // The bound as it is written in the code, such as UpToEvent('3'), for the messages that name it.
    private readonly string _text;

    // The constructor is private, so that every instance comes from one of the factories.
    private UpperBound(string text, Bound databaseBound)
    {
        _text = text;
        DatabaseBound = databaseBound;
    }

    internal Bound DatabaseBound { get; }

    /// <summary>
    /// Ends a read with the event of the given ID, including it.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <returns>The bound.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventId"/> is null.</exception>
    public static UpperBound UpToEvent(string eventId) => Of(nameof(UpToEvent), eventId, BoundType.Inclusive);

    /// <summary>
    /// Ends a read before the event of the given ID, leaving it out, such as for the previous page
    /// before the first event of a page, read <see cref="ReadOrder.NewestFirst"/>.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <returns>The bound.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventId"/> is null.</exception>
    public static UpperBound BeforeEvent(string eventId) => Of(nameof(BeforeEvent), eventId, BoundType.Exclusive);

    /// <summary>
    /// Returns the bound as it is written in the code, such as <c>UpToEvent('3')</c>.
    /// </summary>
    /// <returns>The bound as text.</returns>
    public override string ToString() => _text;

    private static UpperBound Of(string name, string eventId, BoundType type)
    {
        ArgumentNullException.ThrowIfNull(eventId);

        return new($"{name}({Quoted.Of(eventId)})", new Bound(eventId, type));
    }
}
