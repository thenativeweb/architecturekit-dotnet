namespace ArchitectureKit;

/// <summary>
/// What a read from the latest event of a type does if the subject has no event of the type (see
/// <see cref="LowerBound.FromLatestEvent"/>).
/// </summary>
/// <remarks>
/// The default value is <see cref="ReadEverything"/>, so a value that was never set reads more
/// than needed at worst, but never leaves an event out.
/// </remarks>
public enum IfLatestEventIsMissing
{
    /// <summary>
    /// Reads as if there were no lower bound, from the first event on.
    /// </summary>
    ReadEverything,

    /// <summary>
    /// Reads no event at all.
    /// </summary>
    ReadNothing,
}
