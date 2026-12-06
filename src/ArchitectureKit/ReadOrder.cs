namespace ArchitectureKit;

/// <summary>
/// The order in which a read hands out events (see <see cref="ReadOptions.Order"/>).
/// </summary>
public enum ReadOrder
{
    /// <summary>
    /// The oldest event first, which is the order in which the events were written.
    /// </summary>
    OldestFirst,

    /// <summary>
    /// The newest event first. The bounds stay what they are, so that a read with
    /// <see cref="UpperBound.BeforeEvent"/> pages backwards.
    /// </summary>
    NewestFirst,
}
