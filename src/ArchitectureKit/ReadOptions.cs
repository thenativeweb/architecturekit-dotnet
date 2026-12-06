using System;
using System.Diagnostics;
using EventSourcingDb.Types;
using DatabaseOrder = EventSourcingDb.Types.Order;

namespace ArchitectureKit;

/// <summary>
/// The options of a read (see <see cref="Store.ReadAsync"/>): where it starts, where it ends, and
/// in which order it hands out the events. Without options, a read hands out every event, oldest
/// first.
/// </summary>
public sealed record ReadOptions
{
    /// <summary>
    /// Gets where the read starts, or <see langword="null"/> to start with the first event.
    /// </summary>
    public LowerBound? LowerBound { get; init; }

    /// <summary>
    /// Gets where the read ends, or <see langword="null"/> to end with the last event.
    /// </summary>
    public UpperBound? UpperBound { get; init; }

    /// <summary>
    /// Gets the order in which the read hands out the events. The default is
    /// <see cref="ReadOrder.OldestFirst"/>.
    /// </summary>
    public ReadOrder Order { get; init; }

    /// <summary>
    /// Checks the options the way a read checks them before it asks the database, without
    /// reading, so that a read that would be refused can be refused before a side effect, such as
    /// recording who reads.
    /// </summary>
    /// <remarks>
    /// The database may still refuse a read with options that pass, such as one from the latest
    /// event of a type that lies after the upper bound.
    /// </remarks>
    /// <exception cref="ArgumentException">The options contradict each other, or have an order that is not one of <see cref="ReadOrder"/>.</exception>
    /// <exception cref="NotARevisionException">The ID of a bound is not a revision.</exception>
    /// <exception cref="EmptyRangeException">The bounds leave no room for an event.</exception>
    public void Check()
    {
        // A contradiction is a mistake in the code, so it is refused before the IDs, which may come
        // from a caller, so that it is never hidden behind one of those.
        if (!Enum.IsDefined(Order))
        {
            throw new ArgumentException($"The read options have an order that is neither OldestFirst nor NewestFirst, but {Order}.");
        }

        if (LowerBound?.LatestEvent is not null && Order == ReadOrder.NewestFirst)
        {
            throw new ArgumentException($"The database reads from the latest event of a type only oldest first, but the read options have {LowerBound} and NewestFirst.");
        }

        CheckRange(LowerBound?.DatabaseBound, UpperBound?.DatabaseBound);
    }

    // Returns the options for the client, for the given subjects. Only the order that differs from
    // the default of the database is given, as the other languages of ArchitectureKit do.
    internal ReadEventsOptions ToDatabaseOptions(Subjects subjects) =>
        new(
            Recursive: subjects.IsTree,
            Order: Order == ReadOrder.NewestFirst ? DatabaseOrder.Antichronological : null,
            LowerBound: LowerBound?.DatabaseBound,
            UpperBound: UpperBound?.DatabaseBound,
            FromLatestEvent: LowerBound?.LatestEvent);

    // Refuses bounds that leave no room for an event, before the database is asked. The range runs
    // from the first ID that may lie in it up to the end, which is the first ID that may not; it is
    // empty if the one is not before the other. The lower bound of FromLatestEvent is not known
    // before the database is asked, so it counts as none, and only a range that is empty from the
    // first event on is refused with it. A range that is empty only for now, since it lies after
    // the last event written so far, is left to the database, which hands out no event for it.
    private static void CheckRange(Bound? lower, Bound? upper)
    {
        // The IDs are read before the range, which cannot be told without them, the lower one
        // first.
        ulong first = 0;
        if (lower is not null)
        {
            first = Revision.Parse(lower.Id);
            if (lower.Type == BoundType.Exclusive)
            {
                first++;
            }
        }

        var end = Revision.Largest + 1;
        if (upper is not null)
        {
            end = Revision.Parse(upper.Id);
            if (upper.Type == BoundType.Inclusive)
            {
                end++;
            }
        }

        if (first >= end)
        {
            throw new EmptyRangeException($"The range is empty, since no event can lie {DescribeRange(lower, upper)}.");
        }
    }

    // Describes an empty range, naming the IDs as they are given, such as "from '2' up to '1'".
    // Without an upper bound, a range is empty only after the largest revision, and without any
    // bound, it is never empty.
    private static string DescribeRange(Bound? lower, Bound? upper) =>
        (lower, upper) switch
        {
            ({ } after, null) => $"after {Quoted.Of(after.Id)}",
            (null, { } end) => Ending(end),
            ({ Type: BoundType.Exclusive } after, { } end) => $"after {Quoted.Of(after.Id)} and {Ending(end)}",
            ({ } from, { Type: BoundType.Inclusive } end) => $"from {Quoted.Of(from.Id)} {Ending(end)}",
            ({ } from, { } end) => $"from {Quoted.Of(from.Id)} and {Ending(end)}",
            (null, null) => throw new UnreachableException("A read without bounds always leaves room for an event."),
        };

    private static string Ending(Bound upper) =>
        upper.Type == BoundType.Inclusive ? $"up to {Quoted.Of(upper.Id)}" : $"before {Quoted.Of(upper.Id)}";
}
