using System.Collections.Generic;
using System.Threading;

namespace ArchitectureKit;

/// <summary>
/// A read model that queries read from. It hands out its items, and a query filters, orders, and
/// projects them into whatever an answer needs, for example with the operators of LINQ.
/// </summary>
/// <remarks>
/// The interface is asynchronous, so that a view in a database can implement it as well as one in
/// memory. A failure while the items are handed out is an exception of the enumeration.
/// </remarks>
/// <typeparam name="TItem">The type of the items.</typeparam>
public interface IView<TItem> where TItem : class
{
    /// <summary>
    /// Hands out every item of the view.
    /// </summary>
    /// <param name="cancellationToken">The token to stop handing out the items with.</param>
    /// <returns>The items.</returns>
    IAsyncEnumerable<TItem> AllAsync(CancellationToken cancellationToken = default);
}
