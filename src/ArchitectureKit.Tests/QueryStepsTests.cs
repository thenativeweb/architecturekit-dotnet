using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using static ArchitectureKit.Tests.QueryExtensionsTests;

namespace ArchitectureKit.Tests;

// The kit leaves filtering, ordering, paging, and projecting to the operators of LINQ for
// IAsyncEnumerable<T>. These tests pin down what the documentation and the HTTP API rely on, so
// that a change of those operators shows.
public class QueryStepsTests
{
    // Filter, then order, then page: the order of the steps is the caller's.
    [Fact]
    public async Task Compose()
    {
        var titles = await Cursor.Counting()
            .Where(book => book.Year > 1960)
            .OrderBy(book => book.Year)
            .Take(2)
            .Select(book => book.Title)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Dune", "Neuromancer"], titles);
    }

    // The view fails after three books, as a cursor of a database whose connection breaks. Taking
    // two would not need the third one, but the order needs all of them, so the failure reaches the
    // result.
    [Fact]
    public async Task CarryAFailureOfTheViewThroughToTheResult()
    {
        var cursor = Cursor.FailingAt(3);

        var exception = await Assert.ThrowsAsync<TransientException>(() => cursor
            .Where(book => book.Year > 1960)
            .OrderBy(book => book.Year)
            .Take(2)
            .ToListAsync(TestContext.Current.CancellationToken)
            .AsTask());

        Assert.Same(cursor.Failure, exception);
    }

    // Without an order, the two books are there before the view fails.
    [Fact]
    public async Task ReadNoFurtherThanTheResultNeeds()
    {
        var cursor = Cursor.FailingAt(3);

        var books = await cursor
            .Where(book => book.Year > 1960)
            .Take(2)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([Library[0], Library[1]], books);
        Assert.Equal(2, cursor.Pulled);
    }

    // A failure is not an item, so skipping items does not skip it.
    [Fact]
    public async Task HandOnAFailureAmongTheItemsThatAreSkipped()
    {
        var cursor = Cursor.FailingAt(2);

        var exception = await Assert.ThrowsAsync<TransientException>(() => cursor.Skip(3).ToListAsync(TestContext.Current.CancellationToken).AsTask());

        Assert.Same(cursor.Failure, exception);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReadNothingToTakeNothing(int count)
    {
        var cursor = Cursor.FailingAt(0);

        Assert.Empty(await cursor.Take(count).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, cursor.Pulled);
    }

    [Fact]
    public async Task OrderNothingBeforeTheOrderIsReadAndEverythingAnewEveryTime()
    {
        var cursor = Cursor.Counting();

        var sorted = cursor.OrderBy(book => book.Year);

        Assert.Equal(0, cursor.Pulled);

        await sorted.ToListAsync(TestContext.Current.CancellationToken);
        await sorted.ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2 * Library.Length, cursor.Pulled);
    }

    // Sorting a handful of items is stable even with an unstable sort, so it takes more of them to
    // tell the two apart.
    [Fact]
    public async Task OrderStably()
    {
        var shelf = Enumerable.Range(0, 100).Select(index => new Book($"{index:D3}", index % 3)).ToArray();

        var ascending = await shelf.ToAsyncEnumerable().OrderBy(book => book.Year).ToListAsync(TestContext.Current.CancellationToken);
        var descending = await shelf.ToAsyncEnumerable().OrderByDescending(book => book.Year).ToListAsync(TestContext.Current.CancellationToken);

        AssertKeepsTheOrderWithinAYear(ascending);
        AssertKeepsTheOrderWithinAYear(descending);
    }

    private static void AssertKeepsTheOrderWithinAYear(List<Book> sorted)
    {
        for (var index = 1; index < sorted.Count; index++)
        {
            if (sorted[index - 1].Year == sorted[index].Year)
            {
                Assert.True(string.CompareOrdinal(sorted[index - 1].Title, sorted[index].Title) < 0, "Books of the same year changed their order.");
            }
        }
    }
}
