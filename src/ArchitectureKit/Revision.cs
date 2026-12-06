using System;
using System.Collections.Generic;
using System.Globalization;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Reads revisions, which are the IDs of events: decimal numbers from 0 to 2^63-1, written as
/// text.
/// </summary>
public static class Revision
{
    // The database numbers its events with signed 64-bit integers, so a revision ends at 2^63-1; a
    // larger number is no event ID it could ever hand out, and it refuses one as a precondition.
    internal const ulong Largest = long.MaxValue;

    /// <summary>
    /// Reads a revision as the number it stands for. Use it to check a revision that comes from
    /// outside, such as one a caller hands over, and to get at its number.
    /// </summary>
    /// <remarks>
    /// A revision consists of decimal digits only, and leading zeros are allowed. Anything else is
    /// refused, such as a sign, spaces, or a number beyond 2^63-1, and so is the empty string,
    /// which is the ID of no event.
    /// </remarks>
    /// <param name="revision">The revision to read.</param>
    /// <returns>The number of the revision.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="revision"/> is null.</exception>
    /// <exception cref="NotARevisionException"><paramref name="revision"/> is not a revision.</exception>
    public static ulong Parse(string revision)
    {
        ArgumentNullException.ThrowIfNull(revision);

        return TryParse(revision, out var number) ? number : throw new NotARevisionException(revision);
    }

    /// <summary>
    /// Compares two revisions as the numbers they stand for, never as text, since <c>"10"</c>
    /// sorts before <c>"9"</c> as text. No revision, which a view has before it has seen anything,
    /// comes before every revision.
    /// </summary>
    /// <param name="left">The one revision, or <see langword="null"/> for none.</param>
    /// <param name="right">The other revision, or <see langword="null"/> for none.</param>
    /// <returns>A negative number if <paramref name="left"/> comes before <paramref name="right"/>, zero if both are the same, and a positive number otherwise.</returns>
    /// <exception cref="NotARevisionException"><paramref name="left"/> or <paramref name="right"/> is not a revision.</exception>
    public static int Compare(string? left, string? right)
    {
        // Both sides are read before either is compared, so that a value that is no revision is
        // refused even next to no revision at all.
        ulong? leftNumber = left is null ? null : Parse(left);
        ulong? rightNumber = right is null ? null : Parse(right);

        // No revision cannot be folded into a number, since "0" is the ID of the first event.
        return (leftNumber, rightNumber) switch
        {
            (null, null) => 0,
            (null, _) => -1,
            (_, null) => 1,
            ({ } leftValue, { } rightValue) => leftValue.CompareTo(rightValue),
        };
    }

    /// <summary>
    /// Returns the revision of a write, which is the highest ID among the events it wrote, such as
    /// those that <see cref="Store.ExecuteAsync"/> returns. It is the revision a reader has to see
    /// before the write shows up in a view.
    /// </summary>
    /// <remarks>
    /// The order of the events does not matter. An ID that is not a revision, which the database
    /// never hands out, is left out.
    /// </remarks>
    /// <param name="events">The events of the write.</param>
    /// <returns>The revision of the write, or <see langword="null"/> if it wrote nothing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="events"/> is null.</exception>
    public static string? Of(IEnumerable<Event> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        string? highest = null;
        ulong highestNumber = 0;

        foreach (var @event in events)
        {
            if (TryParse(@event.Id, out var number) && (highest is null || number > highestNumber))
            {
                highest = @event.Id;
                highestNumber = number;
            }
        }

        return highest;
    }

    // Reads a revision as Parse does, but tells whether it is one rather than throwing, for the
    // IDs the database hands out, which are revisions anyway.
    internal static bool TryParse(string revision, out ulong number)
    {
        // The digits are checked by hand, since even the narrowest number style of .NET accepts
        // digits beyond ASCII, such as Arabic-Indic ones, in some cultures.
        var isDecimal = revision.Length > 0 && revision.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;

        if (isDecimal && ulong.TryParse(revision, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number <= Largest)
        {
            return true;
        }

        number = 0;
        return false;
    }
}
