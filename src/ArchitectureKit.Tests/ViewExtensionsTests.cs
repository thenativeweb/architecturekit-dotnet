using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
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

    // The items are shown in a message, rather than embedded in HTML, so neither letters nor the
    // characters of HTML are escaped, as in the JSON of a precondition, to keep a title like this
    // one readable.
    [Fact]
    public async Task ShowsTheItemsAsReadableJson()
    {
        var view = BookView(new Book("1", "G\u00f6del, Escher, Bach & O'Reilly"));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Book("1", "G\u00f6del <Escher> \u2013 Bach")));

        Assert.Equal("The item at index 0 is {\"id\":\"1\",\"title\":\"G\u00f6del, Escher, Bach & O'Reilly\"}, but {\"id\":\"1\",\"title\":\"G\u00f6del <Escher> \u2013 Bach\"} was expected.", exception.Message);
    }

    // A record compares a list or a dictionary it holds by reference, so the items are compared by
    // what they hold instead.
    [Fact]
    public async Task AcceptsItemsThatAreEqualByWhatTheyHold()
    {
        var view = ShelfView(new Shelf("a", ["1", "2"], new() { ["genre"] = "fiction" }));

        await view.ExpectItemsAsync(new Shelf("a", ["1", "2"], new() { ["genre"] = "fiction" }));
    }

    // The compiler creates a type of its own for a list of one element and for a list spread from
    // another one, as a projection may build it, so the lists are compared by their content.
    [Fact]
    public async Task AcceptsItemsWhoseListsWereCreatedDifferently()
    {
        var view = TaggedView(new Tagged("a", Spread("science-fiction", "classic")), new Tagged("b", Spread("poetry")));

        await view.ExpectItemsAsync(new Tagged("a", ["science-fiction", "classic"]), new Tagged("b", ["poetry"]));
        await view.ExpectItemsAsync(new Tagged("a", new List<string> { "science-fiction", "classic" }), new Tagged("b", new[] { "poetry" }));
    }

    [Fact]
    public async Task ReportsItemsWhoseListsWereCreatedDifferentlyAndHoldOtherElements()
    {
        var view = TaggedView(new Tagged("a", Spread("science-fiction")));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Tagged("a", ["poetry"])));

        Assert.Equal("""The item at index 0 is {"id":"a","tags":["science-fiction"]}, but {"id":"a","tags":["poetry"]} was expected.""", exception.Message);
    }

    // An item is never stored, so it may hold a value tuple, whose data is held in fields, which
    // the store does not write into an event. The item is shown with its fields all the same, so
    // that the message shows where it differs.
    [Fact]
    public async Task ShowsTheFieldsOfAnItemThatHoldsAValueTuple()
    {
        var view = PlacedView(new Placed("a", ["fiction", "classic"], (1, 2)));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Placed("a", ["fiction", "poetry"], (1, 2))));

        Assert.Equal(
            """The item at index 0 is {"id":"a","tags":["fiction","classic"],"position":{"item1":1,"item2":2}}, but {"id":"a","tags":["fiction","poetry"],"position":{"item1":1,"item2":2}} was expected.""",
            exception.Message);
    }

    [Fact]
    public async Task SaysSoIfTwoItemsThatDifferAreWrittenAsTheSameJson()
    {
        var view = NoteView(new Note("a", "draft"));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Note("a", "final")));

        Assert.Equal(
            """The item at index 0 is {"id":"a"}, but {"id":"a"} was expected. Both are written as the same JSON, so they differ in something it does not show, such as a field that is not written, or the type of a value.""",
            exception.Message);
    }

    // An item that cannot be written as JSON is described by its text, which may be the same for
    // two items that differ, but is no JSON.
    [Fact]
    public async Task DoesNotSaySoForItemsThatCannotBeWrittenAsJson()
    {
        var view = LoopView(new Loop(1));

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => view.ExpectItemsAsync(new Loop(2)));

        Assert.Equal($"The item at index 0 is {typeof(Loop)}, but {typeof(Loop)} was expected.", exception.Message);
    }

    // A number that JSON cannot hold, such as an average over nothing, or a property that fails
    // while it is read cannot be written as JSON either, so the item is described by its text,
    // and an item whose text fails as well by the name of its type.
    [Fact]
    public async Task DescribesAnItemThatCannotBeWrittenAsJsonByItsText()
    {
        var averages = AverageView(new Average("1", double.NaN));

        var mismatch = await Assert.ThrowsAsync<ExpectationFailedException>(() => averages.ExpectItemsAsync(new Average("1", 0)));
        var count = await Assert.ThrowsAsync<ExpectationFailedException>(() => averages.ExpectItemsAsync());

        Assert.Equal("""The item at index 0 is Average { Id = 1, Value = NaN }, but {"id":"1","value":0} was expected.""", mismatch.Message);
        Assert.Equal("Expected 0 items, got 1 item: Average { Id = 1, Value = NaN }.", count.Message);

        var ratios = RatioView(new Ratio("1", 0, 0));

        var failing = await Assert.ThrowsAsync<ExpectationFailedException>(() => ratios.ExpectItemsAsync(new Ratio("1", 1, 1)));

        Assert.Equal("""The item at index 0 is Ratio, but {"id":"1","count":1,"total":1,"share":1} was expected.""", failing.Message);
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

    private static InMemoryView<string, Placed> PlacedView(params Placed[] items)
    {
        var view = new InMemoryView<string, Placed>(item => item.Id);
        for (var index = 0; index < items.Length; index++)
        {
            view.Insert(Stored.Envelope("/books", $"{index}", new BookShelved()), items[index]);
        }

        return view;
    }

    private static InMemoryView<string, Tagged> TaggedView(params Tagged[] items)
    {
        var view = new InMemoryView<string, Tagged>(item => item.Id);
        for (var index = 0; index < items.Length; index++)
        {
            view.Insert(Stored.Envelope("/books", $"{index}", new BookShelved()), items[index]);
        }

        return view;
    }

    private static InMemoryView<string, Note> NoteView(params Note[] notes)
    {
        var view = new InMemoryView<string, Note>(note => note.Id);
        for (var index = 0; index < notes.Length; index++)
        {
            view.Insert(Stored.Envelope("/notes", $"{index}", new BookShelved()), notes[index]);
        }

        return view;
    }

    private static InMemoryView<string, Average> AverageView(params Average[] averages)
    {
        var view = new InMemoryView<string, Average>(average => average.Id);
        for (var index = 0; index < averages.Length; index++)
        {
            view.Insert(Stored.Envelope("/averages", $"{index}", new BookShelved()), averages[index]);
        }

        return view;
    }

    private static InMemoryView<string, Ratio> RatioView(params Ratio[] ratios)
    {
        var view = new InMemoryView<string, Ratio>(ratio => ratio.Id);
        for (var index = 0; index < ratios.Length; index++)
        {
            view.Insert(Stored.Envelope("/ratios", $"{index}", new BookShelved()), ratios[index]);
        }

        return view;
    }

    private static InMemoryView<int, Loop> LoopView(params Loop[] loops)
    {
        var view = new InMemoryView<int, Loop>(loop => loop.Value);
        for (var index = 0; index < loops.Length; index++)
        {
            view.Insert(Stored.Envelope("/loops", $"{index}", new BookShelved()), loops[index]);
        }

        return view;
    }

    // Spreads the values into a list, as a projection that adds to a list does.
    private static IReadOnlyList<string> Spread(params string[] values) => [.. values];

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

    public sealed record Tagged(string Id, IReadOnlyList<string> Tags);

    public sealed record Placed(string Id, IReadOnlyList<string> Tags, (int Row, int Column) Position);

    public sealed record Note(string Id, [property: JsonIgnore] string Draft);

    public sealed record Average(string Id, double Value);

    // Divides by its count, so reading its share fails for a count of zero.
    public sealed record Ratio(string Id, int Count, decimal Total)
    {
        public decimal Share => Total / Count;
    }

    // Refers to itself, so it cannot be written as JSON.
    public sealed class Loop
    {
        public Loop(int value)
        {
            Value = value;
            Self = this;
        }

        public int Value { get; }

        public Loop Self { get; }
    }

    public sealed record BookShelved : IEvent<BookShelved>
    {
        public static string EventType => "io.architecturekit.test.view-extensions.book-shelved";
    }
}
