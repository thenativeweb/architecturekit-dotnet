namespace ArchitectureKit;

/// <summary>
/// What a change of a view did (see <see cref="InMemoryView{TKey, TItem}"/>).
/// </summary>
/// <remarks>
/// Neither <see cref="Missing"/> nor <see cref="AlreadyApplied"/> is a failure, since both happen
/// when events are applied a second time: a later event may have removed the item already.
/// </remarks>
public enum Outcome
{
    /// <summary>
    /// The change was applied to the existing item, or removed it.
    /// </summary>
    Applied,

    /// <summary>
    /// There is no item with the key, so nothing changed.
    /// </summary>
    Missing,

    /// <summary>
    /// The item has seen the event already, or a newer one, so nothing changed.
    /// </summary>
    AlreadyApplied,

    /// <summary>
    /// The change added a new item.
    /// </summary>
    Added,
}
