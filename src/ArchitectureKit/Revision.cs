using System;
using System.Globalization;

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
