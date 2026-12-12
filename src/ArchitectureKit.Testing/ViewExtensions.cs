using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit.Testing;

/// <summary>
/// Reads and checks a view in a test, such as one that a projection was driven into (see
/// <see cref="ProjectionExtensions"/>).
/// </summary>
/// <remarks>
/// There is nothing to stop in a test, so the view is handed a token that is never canceled.
/// </remarks>
public static class ViewExtensions
{
    /// <summary>
    /// Reads every item of the view, which is what a query does before it filters them.
    /// </summary>
    /// <typeparam name="TItem">The type of the items.</typeparam>
    /// <param name="view">The view.</param>
    /// <returns>The items, in the order in which the view hands them out.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    /// <exception cref="ExpectationFailedException">Reading the view failed, also after some of the items, which the exception counts, with the failure as its inner exception.</exception>
    public static async Task<IReadOnlyList<TItem>> ReadItemsAsync<TItem>(this IView<TItem> view)
        where TItem : class
    {
        ArgumentNullException.ThrowIfNull(view);

        var items = new List<TItem>();
        try
        {
            await foreach (var item in view.AllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                items.Add(item);
            }
        }
        catch (Exception exception)
        {
            throw new ExpectationFailedException($"Reading the view failed after {Counted.Of(items.Count, "item")}: {exception.Message}", exception);
        }

        return items;
    }

    /// <summary>
    /// Expects the view to hold exactly the given items, in this order.
    /// </summary>
    /// <remarks>
    /// The items are compared by what they hold rather than with <see cref="object.Equals(object)"/>,
    /// since a record compares a list or a dictionary it holds by reference: two items are the same
    /// if their fields are, two lists or dictionaries if their content is, even if one is a
    /// <c>List</c> and the other an array, or a type that the compiler creates for a collection
    /// expression, and two JSON values if their JSON is.
    /// </remarks>
    /// <typeparam name="TItem">The type of the items.</typeparam>
    /// <param name="view">The view.</param>
    /// <param name="expected">The items the view is expected to hold.</param>
    /// <returns>A task that completes once the items are checked.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> or <paramref name="expected"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="expected"/> hold an item that is null.</exception>
    /// <exception cref="ExpectationFailedException">Reading the view failed, or it holds other items, or the same in another order.</exception>
    public static async Task ExpectItemsAsync<TItem>(this IView<TItem> view, params IEnumerable<TItem> expected)
        where TItem : class
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(expected);

        var expectedItems = expected.ToArray();
        if (expectedItems.Any(item => item is null))
        {
            throw new ArgumentException("The expected items hold an item that is null.", nameof(expected));
        }

        var items = await view.ReadItemsAsync().ConfigureAwait(false);

        if (items.Count != expectedItems.Length)
        {
            throw new ExpectationFailedException($"Expected {Counted.Of(expectedItems.Length, "item")}, got {Described(items)}.");
        }

        for (var index = 0; index < expectedItems.Length; index++)
        {
            if (!Sameness.IsSameContent(items[index], expectedItems[index]))
            {
                throw new ExpectationFailedException(Mismatch(index, items[index], expectedItems[index]));
            }
        }
    }

    // Two items that differ may still be written as the same JSON, if they differ in a field that is
    // not written, or in the type of a value, so the message says so, rather than show two
    // descriptions that look the same and leave the reader to wonder why they fail.
    private static string Mismatch(int index, object? item, object expected)
    {
        var itemJson = JsonOf(item);
        var expectedJson = JsonOf(expected);
        var message = $"The item at index {index} is {itemJson ?? TextOf(item)}, but {expectedJson ?? TextOf(expected)} was expected.";

        return itemJson is not null && itemJson == expectedJson
            ? $"{message} Both are written as the same JSON, so they differ in something it does not show, such as a field that is not written, or the type of a value."
            : message;
    }

    private static string Described<TItem>(IReadOnlyList<TItem> items) =>
        items.Count == 0 ? "no items" : $"{Counted.Of(items.Count, "item")}: {string.Join(", ", items.Select(item => Described(item)))}";

    // Writes an item as JSON, which shows what its lists and dictionaries hold, unlike the text of
    // a record. An item that cannot be written as JSON, such as one that refers to itself, is
    // written as its text, so that the description never hides the failure it describes.
    private static string Described(object? item) => JsonOf(item) ?? TextOf(item);

    // Every failure is caught, not only those of the serializer, since an item fails to be written
    // in more ways than it names: a number that JSON cannot hold, such as NaN, throws an
    // ArgumentException, and a property throws whatever it throws while it is read.
    private static string? JsonOf(object? item)
    {
        if (item is null)
        {
            return "null";
        }

        try
        {
            return JsonSerializer.Serialize(item, item.GetType(), ShownJson.ItemOptions);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // The text of a record reads its properties as well, so it fails where writing it as JSON
    // failed for a property, and the item is named by its type then.
    private static string TextOf(object? item)
    {
        if (item is null)
        {
            return "null";
        }

        try
        {
            return item.ToString() ?? item.GetType().Name;
        }
        catch (Exception)
        {
            return item.GetType().Name;
        }
    }
}
