using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class ViewExtensionsTests
{
    [Fact]
    public async Task ReadsAView()
    {
        var view = BookView(new Book("1", "Dune"), new Book("2", "Solaris"));

        Assert.Equal([new Book("1", "Dune"), new Book("2", "Solaris")], await view.ReadItemsAsync());
    }

    [Fact]
    public async Task ReportsAViewThatCannotBeRead()
    {
        var failure = new InvalidOperationException("The view is gone.");

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => new FailingView(failure).ReadItemsAsync());

        Assert.Equal("Reading the view failed after 0 items: The view is gone.", exception.Message);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task ReportsAViewThatFailsAfterSomeItems()
    {
        var failure = new InvalidOperationException("The view is gone.");

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => new FailingView(failure, new Book("1", "Dune")).ReadItemsAsync());

        Assert.Equal("Reading the view failed after 1 item: The view is gone.", exception.Message);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task AcceptsTheExpectedItemsInTheirOrder()
    {
        var view = BookView(new Book("1", "Dune"), new Book("2", "Solaris"));

        await view.ExpectItemsAsync(new Book("1", "Dune"), new Book("2", "Solaris"));
        await BookView().ExpectItemsAsync();
    }

    [Fact]
    public async Task ReportsTheWrongCount()
    {
        var view = BookView(new Book("1", "Dune"), new Book("2", "Solaris"));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Book("1", "Dune")));

        Assert.Equal("""Expected 1 item, got 2 items: {"id":"1","title":"Dune"}, {"id":"2","title":"Solaris"}.""", exception.Message);
    }

    [Fact]
    public async Task ReportsAViewWithoutItems()
    {
        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => BookView().ExpectItemsAsync(new Book("1", "Dune")));

        Assert.Equal("Expected 1 item, got no items.", exception.Message);
    }

    [Fact]
    public async Task ReportsTheWrongContent()
    {
        var view = BookView(new Book("1", "Dune"), new Book("2", "Solaris"));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Book("1", "Dune"), new Book("2", "Ubik")));

        Assert.Equal("""The item at index 1 is {"id":"2","title":"Solaris"}, but {"id":"2","title":"Ubik"} was expected.""", exception.Message);
    }

    [Fact]
    public async Task ReportsTheSameItemsInAnotherOrder()
    {
        var view = BookView(new Book("1", "Dune"), new Book("2", "Solaris"));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Book("2", "Solaris"), new Book("1", "Dune")));

        Assert.Equal("""The item at index 0 is {"id":"1","title":"Dune"}, but {"id":"2","title":"Solaris"} was expected.""", exception.Message);
    }

    // A record compares a list or a dictionary it holds by reference, so the items are compared by
    // what they hold instead.
    [Fact]
    public async Task AcceptsItemsThatAreEqualByWhatTheyHold()
    {
        var view = ShelfView(new Shelf("a", ["1", "2"], new() { ["genre"] = "fiction" }));

        await view.ExpectItemsAsync(new Shelf("a", ["1", "2"], new() { ["genre"] = "fiction" }));
    }

    [Fact]
    public async Task ReportsAnItemThatDiffersOnlyInsideAList()
    {
        var view = ShelfView(new Shelf("a", ["1", "2"], new() { ["genre"] = "fiction" }));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Shelf("a", ["1", "3"], new() { ["genre"] = "fiction" })));

        Assert.Equal(
            """The item at index 0 is {"id":"a","bookIds":["1","2"],"labels":{"genre":"fiction"}}, but {"id":"a","bookIds":["1","3"],"labels":{"genre":"fiction"}} was expected.""",
            exception.Message);
    }

    [Fact]
    public async Task ReportsAnItemThatDiffersOnlyInsideADictionary()
    {
        var view = ShelfView(new Shelf("a", ["1"], new() { ["genre"] = "fiction" }));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Shelf("a", ["1"], new() { ["genre"] = "poetry" })));

        Assert.StartsWith("The item at index 0 is ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportsTheWrongCountOfItemsThatHoldLists()
    {
        var view = ShelfView(new Shelf("a", ["1"], []), new Shelf("b", ["2"], []));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Shelf("a", ["1"], [])));

        Assert.StartsWith("Expected 1 item, got 2 items: ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReportsAViewThatFailsAfterTheExpectedItems()
    {
        var failure = new InvalidOperationException("The view is gone.");

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => new FailingView(failure, new Book("1", "Dune")).ExpectItemsAsync(new Book("1", "Dune")));

        Assert.Equal("Reading the view failed after 1 item: The view is gone.", exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNullForWhatItNeeds()
    {
        Assert.Equal("view", (await Assert.ThrowsAsync<ArgumentNullException>(() => ViewExtensions.ReadItemsAsync<Book>(null!))).ParamName);
        Assert.Equal("view", (await Assert.ThrowsAsync<ArgumentNullException>(() => ViewExtensions.ExpectItemsAsync<Book>(null!))).ParamName);
        Assert.Equal("expected", (await Assert.ThrowsAsync<ArgumentNullException>(() => BookView().ExpectItemsAsync((IEnumerable<Book>)null!))).ParamName);

        var exception = await Assert.ThrowsAsync<ArgumentException>(() => BookView().ExpectItemsAsync(new Book("1", "Dune"), null!));
        Assert.Equal("expected", exception.ParamName);
        Assert.StartsWith("The expected items hold an item that is null.", exception.Message, StringComparison.Ordinal);
    }

    private static InMemoryView<string, Book> BookView(params Book[] books)
    {
        var view = new InMemoryView<string, Book>(book => book.Id);
        for (var index = 0; index < books.Length; index++)
        {
            view.Insert(Stored.Envelope("/books", $"{index}", new BookShelved()), books[index]);
        }

        return view;
    }

    private static InMemoryView<string, Shelf> ShelfView(params Shelf[] shelves)
    {
        var view = new InMemoryView<string, Shelf>(shelf => shelf.Id);
        for (var index = 0; index < shelves.Length; index++)
        {
            view.Insert(Stored.Envelope("/shelves", $"{index}", new BookShelved()), shelves[index]);
        }

        return view;
    }

    // A view that hands out the given items, and then fails.
    private sealed class FailingView(Exception failure, params Book[] books) : IView<Book>
    {
        public async IAsyncEnumerable<Book> AllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var book in books)
            {
                yield return book;
            }

            await Task.Yield();

            throw failure;
        }
    }

    public sealed record Book(string Id, string Title);

    public sealed record Shelf(string Id, List<string> BookIds, Dictionary<string, string> Labels);

    public sealed record BookShelved : IEvent<BookShelved>
    {
        public static string EventType => "io.architecturekit.test.view-extensions.book-shelved";
    }
}
