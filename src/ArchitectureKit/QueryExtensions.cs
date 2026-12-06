using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// Turns the items of a query into the one result it expects.
/// </summary>
/// <remarks>
/// <para>
/// A query filters, orders, pages, and projects the items of a view with the operators of LINQ for
/// <see cref="IAsyncEnumerable{T}"/>, which hand on a failure of the view unchanged. Only two
/// results need more than those operators offer: one item that must be there exactly once, with
/// a failure of its own for none and for several, and the first item, if there is one, also when
/// it is the default value of a value type.
/// </para>
/// <para>
/// Their names differ from <c>SingleAsync</c> and <c>FirstAsync</c> of LINQ, which a call could
/// otherwise not tell apart from these. A failure of the view comes unchanged, so that it keeps
/// its category, and so does a cancellation of the view. As with the operators of LINQ, the items
/// are checked as soon as a method is called, rather than once its task is awaited.
/// </para>
/// </remarks>
public static class QueryExtensions
{
    /// <summary>
    /// Returns the one item that a query expects.
    /// </summary>
    /// <remarks>
    /// It reads up to the second item. So a failure that comes after the first item, but before a
    /// second one or the end, is thrown, since the item can only be called the single one once the
    /// items have ended. A failure after a second item goes unnoticed, since there are too many
    /// either way.
    /// </remarks>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="items">The items of the query.</param>
    /// <param name="cancellationToken">The token to stop reading the items with, which is handed to them.</param>
    /// <returns>The one item.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    /// <exception cref="NoItemsException">There are no items.</exception>
    /// <exception cref="TooManyItemsException">There is more than one item.</exception>
    public static Task<T> SingleItemAsync<T>(this IAsyncEnumerable<T> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        return SingleItemCoreAsync(items, cancellationToken);
    }

    /// <summary>
    /// Returns the first item, if there is one.
    /// </summary>
    /// <remarks>
    /// It reads no further than the first item, so a failure that would come after it goes
    /// unnoticed.
    /// </remarks>
    /// <typeparam name="T">The type of the items.</typeparam>
    /// <param name="items">The items of the query.</param>
    /// <param name="cancellationToken">The token to stop reading the items with, which is handed to them.</param>
    /// <returns>Whether there was a first item, and the item, which is the default value if there was none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is null.</exception>
    public static Task<(bool IsFound, T Item)> FirstItemAsync<T>(this IAsyncEnumerable<T> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        return FirstItemCoreAsync(items, cancellationToken);
    }

    private static async Task<T> SingleItemCoreAsync<T>(IAsyncEnumerable<T> items, CancellationToken cancellationToken)
    {
        var enumerator = items.GetAsyncEnumerator(cancellationToken);
        await using (enumerator.ConfigureAwait(false))
        {
            if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                throw new NoItemsException();
            }

            var only = enumerator.Current;

            if (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                throw new TooManyItemsException();
            }

            return only;
        }
    }

    private static async Task<(bool IsFound, T Item)> FirstItemCoreAsync<T>(IAsyncEnumerable<T> items, CancellationToken cancellationToken)
    {
        var enumerator = items.GetAsyncEnumerator(cancellationToken);
        await using (enumerator.ConfigureAwait(false))
        {
            if (await enumerator.MoveNextAsync().ConfigureAwait(false))
            {
                return (true, enumerator.Current);
            }

            // The null-forgiving operator stands for what a tuple cannot express: an out parameter
            // could tie the nullability of the item to whether it was found, with MaybeNullWhen,
            // but an element of a tuple cannot, so the item is the default value, as documented.
            return (false, default!);
        }
    }
}
