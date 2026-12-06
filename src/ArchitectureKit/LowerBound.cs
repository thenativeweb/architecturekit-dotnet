using System;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Where a read starts (see <see cref="ReadOptions.LowerBound"/>).
/// </summary>
/// <remarks>
/// IDs ascend across all subjects, so the event of a bound does not have to be one of the subjects
/// that are read. The IDs are checked when the read is, by <see cref="ReadOptions.Check"/>, rather
/// than here, so that a bound may hold an ID that a caller handed over, and the read refuses it.
/// </remarks>
public sealed record LowerBound
{
    // The bound as it is written in the code, such as FromEvent('3'), for the messages that name it.
    private readonly string _text;

    // A bound has a lower bound for the database, or reads from the latest event of a type, never
    // both. The constructor is private, so that every instance comes from one of the factories.
    private LowerBound(string text, Bound? databaseBound, ReadFromLatestEvent? latestEvent)
    {
        _text = text;
        DatabaseBound = databaseBound;
        LatestEvent = latestEvent;
    }

    internal Bound? DatabaseBound { get; }

    internal ReadFromLatestEvent? LatestEvent { get; }

    /// <summary>
    /// Starts a read with the event of the given ID, including it.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <returns>The bound.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventId"/> is null.</exception>
    public static LowerBound FromEvent(string eventId) => Of(nameof(FromEvent), eventId, BoundType.Inclusive);

    /// <summary>
    /// Starts a read after the event of the given ID, leaving it out, such as for the next page
    /// after the last event of a page.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <returns>The bound.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="eventId"/> is null.</exception>
    public static LowerBound AfterEvent(string eventId) => Of(nameof(AfterEvent), eventId, BoundType.Exclusive);

    /// <summary>
    /// Starts a read with the latest event of the given type, including it, such as to read from
    /// the last snapshot or reset on.
    /// </summary>
    /// <remarks>
    /// The latest event is looked for on the given subject alone, not on the subjects below it, and
    /// the subject does not have to be one of those that are read. If the latest event lies after
    /// the upper bound, the database refuses the read, which fails with a
    /// <see cref="PermanentException"/>. The database reads this way only oldest first.
    /// </remarks>
    /// <param name="subject">The subject to look for the latest event on.</param>
    /// <param name="eventType">The type of the event.</param>
    /// <param name="ifMissing">What to read if the subject has no event of the type.</param>
    /// <returns>The bound.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> or <paramref name="eventType"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="subject"/> does not start with a slash.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ifMissing"/> is not one of <see cref="IfLatestEventIsMissing"/>.</exception>
    public static LowerBound FromLatestEvent(string subject, string eventType, IfLatestEventIsMissing ifMissing)
    {
        Subjects.Checked(subject);
        ArgumentNullException.ThrowIfNull(eventType);

        var databaseIfMissing = ifMissing switch
        {
            IfLatestEventIsMissing.ReadEverything => ReadIfEventIsMissing.ReadEverything,
            IfLatestEventIsMissing.ReadNothing => ReadIfEventIsMissing.ReadNothing,
            _ => throw new ArgumentOutOfRangeException(nameof(ifMissing), ifMissing, $"FromLatestEvent needs ReadEverything or ReadNothing, not {ifMissing}."),
        };

        return new(
            $"{nameof(FromLatestEvent)}({Quoted.Of(subject)}, {Quoted.Of(eventType)})",
            databaseBound: null,
            new ReadFromLatestEvent(subject, eventType, databaseIfMissing));
    }

    /// <summary>
    /// Returns the bound as it is written in the code, such as <c>FromEvent('3')</c>.
    /// </summary>
    /// <returns>The bound as text.</returns>
    public override string ToString() => _text;

    private static LowerBound Of(string name, string eventId, BoundType type)
    {
        ArgumentNullException.ThrowIfNull(eventId);

        return new($"{name}({Quoted.Of(eventId)})", new Bound(eventId, type), latestEvent: null);
    }
}
