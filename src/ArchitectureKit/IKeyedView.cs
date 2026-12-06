using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// A view that also finds an item by its key, without going through every item.
/// </summary>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TItem">The type of the items.</typeparam>
public interface IKeyedView<TKey, TItem> : IView<TItem>
    where TKey : notnull
    where TItem : class
{
    /// <summary>
    /// Returns the item with the given key.
    /// </summary>
    /// <param name="key">The key of the item.</param>
    /// <param name="cancellationToken">The token to stop with.</param>
    /// <returns>The item, or <see langword="null"/> if there is none.</returns>
    Task<TItem?> GetAsync(TKey key, CancellationToken cancellationToken = default);
}
