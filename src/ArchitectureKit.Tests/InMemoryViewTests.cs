using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class InMemoryViewTests
{
    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForTheKey()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new InMemoryView<string, Book>(null!));

        Assert.Equal("keyOf", exception.ParamName);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNullForWhatAChangeNeeds()
    {
        var view = BookView();
        Insert(view, "1", new Book("42"));

        Assert.Throws<ArgumentNullException>(() => view.Insert<BookShelved>(null!, new Book("23")));
        Assert.Throws<ArgumentNullException>(() => view.Insert(Event("2"), null!));
        Assert.Throws<ArgumentNullException>(() => view.Upsert<BookShelved>(null!, "42", book => book!));
        Assert.Throws<ArgumentNullException>(() => view.Upsert(Event("2"), null!, book => book!));
        Assert.Throws<ArgumentNullException>(() => view.Upsert(Event("2"), "42", null!));
        Assert.Throws<ArgumentNullException>(() => view.Update<BookShelved>(null!, "42", book => book));
        Assert.Throws<ArgumentNullException>(() => view.Update(Event("2"), null!, book => book));
        Assert.Throws<ArgumentNullException>(() => view.Update(Event("2"), "42", null!));
        Assert.Throws<ArgumentNullException>(() => view.Delete<BookShelved>(null!, "42"));
        Assert.Throws<ArgumentNullException>(() => view.Delete(Event("2"), null!));
        Assert.Throws<ArgumentNullException>(() => view.UpdateWhere<BookShelved>(null!, _ => true, book => book));
        Assert.Throws<ArgumentNullException>(() => view.UpdateWhere(Event("2"), null!, book => book));
        Assert.Throws<ArgumentNullException>(() => view.UpdateWhere(Event("2"), _ => true, null!));
        Assert.Throws<ArgumentNullException>(() => view.DeleteWhere<BookShelved>(null!, _ => true));
        Assert.Throws<ArgumentNullException>(() => view.DeleteWhere(Event("2"), null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => view.GetAsync(null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task InsertsAndGetsItems()
    {
        var view = BookView();

        Assert.Equal(Outcome.Added, view.Insert(Event("1"), new Book("42", Title: "2001")));

        var book = await GetAsync(view, "42");
        Assert.Equal("2001", book.Title);
        Assert.Equal("1", book.Revision);
        Assert.Null(await view.GetAsync("23", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandsOutItemsInTheOrderOfInsertion()
    {
        var view = BookView();
        Insert(view, "1", new Book("a"));
        Insert(view, "2", new Book("b"));
        Insert(view, "3", new Book("c"));

        view.Delete(Event("4"), "b");
        Insert(view, "5", new Book("b"));

        // A key that was deleted and inserted again moves to the end.
        Assert.Equal(["a", "c", "b"], await IdsInAsync(view));
    }

    // Writing while a query holds its result must not change what it holds, and reading the
    // result again must hand out the same items.
    [Fact]
    public async Task HandsOutTheItemsAsTheyWereWhenAskedFor()
    {
        var view = BookView();
        Insert(view, "1", new Book("a"));

        var items = view.AllAsync(TestContext.Current.CancellationToken);
        Insert(view, "2", new Book("b"));

        Assert.Equal(["a"], await IdsOfAsync(items));
        Assert.Equal(["a"], await IdsOfAsync(items));
    }

    [Fact]
    public async Task StopsHandingOutItemsWhenTheCallerDoes()
    {
        var view = BookView();
        Insert(view, "1", new Book("a"));
        Insert(view, "2", new Book("b"));

        var ids = new List<string>();
        await foreach (var book in view.AllAsync(TestContext.Current.CancellationToken))
        {
            ids.Add(book.Id);
            break;
        }

        Assert.Equal(["a"], ids);
    }

    // The same event, applied a second time, and an older one.
    [Fact]
    public async Task SkipsAnInsertThatIsNotNewer()
    {
        var view = BookView();
        Insert(view, "5", new Book("42", Title: "first"));

        Assert.Equal(Outcome.AlreadyApplied, view.Insert(Event("5"), new Book("42", Title: "again")));
        Assert.Equal(Outcome.AlreadyApplied, view.Insert(Event("3"), new Book("42", Title: "older")));

        var book = await GetAsync(view, "42");
        Assert.Equal("first", book.Title);
        Assert.Equal("5", book.Revision);
    }

    [Fact]
    public void RefusesASecondItemWithTheSameKey()
    {
        var view = BookView();
        Insert(view, "1", new Book("42"));

        var exception = Assert.Throws<PermanentException>(() => view.Insert(Event("2"), new Book("42")));

        Assert.Equal("The event 2 inserts an item with the key 42, which is already taken.", exception.Message);
    }

    // The view sets the revision, whatever the change wrote.
    [Fact]
    public async Task UpdatesAnItem()
    {
        var view = BookView();
        Insert(view, "1", new Book("42", Title: "draft"));

        Assert.Equal(Outcome.Applied, view.Update(Event("2"), "42", book => book with { Title = "final", Revision = "made up by the change" }));

        var book = await GetAsync(view, "42");
        Assert.Equal("final", book.Title);
        Assert.Equal("2", book.Revision);
    }

    [Fact]
    public async Task SkipsAnUpdateThatIsNotNewer()
    {
        var view = BookView();
        Insert(view, "2", new Book("42", Title: "current"));

        Assert.Equal(Outcome.AlreadyApplied, view.Update(Event("2"), "42", book => book with { Title = "replayed" }));

        Assert.Equal("current", (await GetAsync(view, "42")).Title);
    }

    [Fact]
    public void ChangesNothingForAMissingItem()
    {
        var view = BookView();

        Assert.Equal(Outcome.Missing, view.Update(Event("1"), "42", book => book with { Title = "x" }));
        Assert.Equal(Outcome.Missing, view.Delete(Event("1"), "42"));
    }

    [Fact]
    public async Task RefusesToChangeTheKey()
    {
        var view = BookView();
        Insert(view, "1", new Book("42", Title: "kept"));

        var exception = Assert.Throws<PermanentException>(() => view.Update(Event("2"), "42", book => book with { Id = "23", Title = "moved" }));

        Assert.Equal("The event 2 changes the key of an item from 42 to 23.", exception.Message);
        Assert.Equal("kept", (await GetAsync(view, "42")).Title);
    }

    // A missing book starts from null, an existing one is changed rather than replaced, and an
    // event that is not newer is skipped.
    [Fact]
    public async Task Upserts()
    {
        var view = BookView();
        Func<Book?, Book> Shelve(string title) => book => new Book("42", Shelf: $"{book?.Shelf}|{title}", Title: title);

        Assert.Equal(Outcome.Added, view.Upsert(Event("1"), "42", Shelve("new")));
        Assert.Equal(new Book("42", "|new", "new", "1"), await GetAsync(view, "42"));

        Assert.Equal(Outcome.Applied, view.Upsert(Event("2"), "42", Shelve("renamed")));
        Assert.Equal(new Book("42", "|new|renamed", "renamed", "2"), await GetAsync(view, "42"));

        Assert.Equal(Outcome.AlreadyApplied, view.Upsert(Event("2"), "42", Shelve("replayed")));
        Assert.Equal("renamed", (await GetAsync(view, "42")).Title);
    }

    [Fact]
    public async Task RefusesToUpsertAnItemUnderAnotherKey()
    {
        var view = BookView();

        var exception = Assert.Throws<PermanentException>(() => view.Upsert(Event("1"), "42", _ => new Book("", Title: "no key set")));

        Assert.Equal("The event 1 upserts an item with the key  under the key 42.", exception.Message);
        Assert.Empty(await IdsInAsync(view));

        Insert(view, "2", new Book("42"));
        Assert.Throws<PermanentException>(() => view.Upsert(Event("3"), "42", book => book! with { Id = "23" }));
    }

    [Fact]
    public async Task DeletesAnItem()
    {
        var view = BookView();
        Insert(view, "5", new Book("42"));

        Assert.Equal(Outcome.AlreadyApplied, view.Delete(Event("3"), "42"));
        Assert.Equal(Outcome.Applied, view.Delete(Event("6"), "42"));

        Assert.Null(await view.GetAsync("42", TestContext.Current.CancellationToken));
    }

    // The book c has seen a newer event already, so only a is changed.
    [Fact]
    public async Task UpdatesAndDeletesWhereItemsMatch()
    {
        var view = BookView();
        Insert(view, "1", new Book("a", Shelf: "left"));
        Insert(view, "2", new Book("b", Shelf: "right"));
        Insert(view, "9", new Book("c", Shelf: "left"));

        Assert.Equal(1, view.UpdateWhere(Event("5"), book => book.Shelf == "left", book => book with { Title = "left" }));
        Assert.Equal(new Book("a", "left", "left", "5"), await GetAsync(view, "a"));

        Assert.Equal(2, view.DeleteWhere(Event("10"), book => book.Shelf == "left"));
        Assert.Equal(["b"], await IdsInAsync(view));
    }

    [Fact]
    public async Task MovesTheRevisionWithAChangeThatDoesNothing()
    {
        var view = BookView();
        Insert(view, "1", new Book("42", Title: "kept"));

        Assert.Equal(Outcome.Applied, view.Update(Event("3"), "42", book => book));
        Assert.Equal(new Book("42", Title: "kept", Revision: "3"), await GetAsync(view, "42"));

        // The revision the view keeps follows the event as well.
        Assert.Equal(Outcome.AlreadyApplied, view.Update(Event("2"), "42", book => book with { Title = "older" }));
        Assert.Equal("kept", (await GetAsync(view, "42")).Title);
    }

    [Fact]
    public async Task KeepsRevisionsWithoutAField()
    {
        var view = new InMemoryView<string, Book>(book => book.Id);
        Insert(view, "5", new Book("42", Title: "current"));

        Assert.Equal(Outcome.AlreadyApplied, view.Update(Event("5"), "42", book => book with { Title = "replayed" }));

        Assert.Null((await GetAsync(view, "42")).Revision);
    }

    public static TheoryData<string, string, string> EventIdsThatAreNoRevisions()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var eventId in new[] { "", "abc", "-1", "1.5", " 1", "9223372036854775808" })
        {
            foreach (var change in ViewChanges.Keys)
            {
                foreach (var target in ViewTargets.Keys)
                {
                    data.Add(eventId, change, target);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EventIdsThatAreNoRevisions))]
    public async Task RefusesAnEventIdThatIsEmptyOrNotARevisionAndChangesNothing(string eventId, string change, string target)
    {
        var fixture = new ViewFixture();
        var before = await fixture.StateAsync();

        var exception = Assert.Throws<PermanentException>(() => ViewChanges[change](fixture, ViewTargets[target], Event("1") with { Id = eventId }));

        Assert.Equal($"An operation on a view needs the ID of the event it applies, not {Quoted(eventId)}.", exception.Message);
        Assert.IsType<NotARevisionException>(exception.InnerException);
        Assert.False(fixture.HasRun);
        Assert.Equal(before, await fixture.StateAsync());
    }

    // What each change hands out on a free key, and on a taken key for an event that is older than
    // the item, or newer. The smallest event ID is older than every item of the fixture, the
    // largest one newer. Null stands for a PermanentException.
    public static TheoryData<string, string, string, string?> EveryRevisionAsAnEventId()
    {
        var expected = new Dictionary<string, (string OnFree, string? OlderOnTaken, string? NewerOnTaken)>
        {
            ["Insert"] = ("Added", "AlreadyApplied", null),
            ["Upsert"] = ("Added", "AlreadyApplied", "Applied"),
            ["Update"] = ("Missing", "AlreadyApplied", "Applied"),
            ["Delete"] = ("Missing", "AlreadyApplied", "Applied"),
            ["UpdateWhere"] = ("0", "0", "1"),
            ["DeleteWhere"] = ("0", "0", "1"),
            ["Index.Update"] = ("0", "0", "1"),
            ["Index.Delete"] = ("0", "0", "1"),
        };

        var data = new TheoryData<string, string, string, string?>();
        foreach (var change in ViewChanges.Keys)
        {
            data.Add(change, "on a free key", "0", expected[change].OnFree);
            data.Add(change, "on a free key", "9223372036854775807", expected[change].OnFree);
            data.Add(change, "on a taken key", "0", expected[change].OlderOnTaken);
            data.Add(change, "on a taken key", "9223372036854775807", expected[change].NewerOnTaken);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryRevisionAsAnEventId))]
    public void AcceptsEveryRevisionAsAnEventId(string change, string target, string eventId, string? expected)
    {
        var fixture = new ViewFixture();

        if (expected is null)
        {
            var exception = Assert.Throws<PermanentException>(() => ViewChanges[change](fixture, ViewTargets[target], Event(eventId)));
            Assert.Null(exception.InnerException);

            return;
        }

        Assert.Equal(expected, ViewChanges[change](fixture, ViewTargets[target], Event(eventId)).ToString());
    }

    // The book never got in, so the next event about it finds nothing to compare with, rather than
    // an ID that is not a revision.
    [Fact]
    public async Task RefusesAnEventIdThatIsNotARevisionWhereItIsGivenNotAtTheNextChange()
    {
        var view = BookView();

        var exception = Assert.Throws<PermanentException>(() => view.Insert(Event("1") with { Id = "abc" }, new Book("42", Title: "draft")));
        Assert.IsType<NotARevisionException>(exception.InnerException);
        Assert.Equal(Outcome.Missing, view.Update(Event("7"), "42", book => book with { Title = "final" }));

        Insert(view, "5", new Book("42", Title: "draft"));

        Assert.Equal(Outcome.Applied, view.Update(Event("7"), "42", book => book with { Title = "final" }));
        Assert.Equal(new Book("42", Title: "final", Revision: "7"), await GetAsync(view, "42"));
    }

    [Fact]
    public void ReportsAFailureAmongSeveralItems()
    {
        var view = BookView();
        Insert(view, "1", new Book("a", Shelf: "left"));
        Insert(view, "2", new Book("b", Shelf: "left"));

        Assert.Throws<PermanentException>(() => view.UpdateWhere(Event("3"), book => book.Shelf == "left", book => book with { Id = "moved" }));
    }

    // Deleting most items makes the view drop them from its order.
    [Fact]
    public async Task StaysInOrderWhenManyItemsAreDeleted()
    {
        var view = BookView();
        for (var number = 0; number < 40; number++)
        {
            Insert(view, $"{number}", new Book($"book-{number:00}"));
        }

        for (var number = 0; number < 30; number++)
        {
            view.Delete(Event("100"), $"book-{number:00}");
        }

        Insert(view, "101", new Book("book-00"));

        Assert.Equal([.. Enumerable.Range(30, 10).Select(number => $"book-{number}"), "book-00"], await IdsInAsync(view));
    }

    // A change that returns null would leave an item behind that is none.
    [Fact]
    public async Task RefusesAChangeThatReturnsNull()
    {
        var view = BookView();
        Insert(view, "1", new Book("42", Title: "kept"));

        var exception = Assert.Throws<PermanentException>(() => view.Update(Event("2"), "42", _ => null!));

        Assert.Equal("The change of the event 2 returned null.", exception.Message);
        Assert.Throws<PermanentException>(() => view.Upsert(Event("2"), "23", book => book!));
        Assert.Throws<PermanentException>(() => view.UpdateWhere(Event("2"), _ => true, _ => null!));
        Assert.Equal(["42"], await IdsInAsync(view));
        Assert.Equal("kept", (await GetAsync(view, "42")).Title);
    }

    // The view runs a change while it holds its lock, so a change that called the view would wait
    // for itself forever. Every call of the view from a function it runs is refused at once.
    public static TheoryData<string> CallsOfTheView() => [.. CallsOf.Keys];

    [Theory]
    [MemberData(nameof(CallsOfTheView))]
    public async Task RefusesACallOfTheViewFromAFunctionItRuns(string call)
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("42", Title: "kept"));

        var exception = Assert.Throws<InvalidOperationException>(() => view.Update(Event("2"), "42", book =>
        {
            CallsOf[call](view, byShelf);

            return book with { Title = "changed" };
        }));

        Assert.Equal(
            "A function that the view runs calls the view or one of its indexes, which would wait for itself, so read what the function needs beforehand.",
            exception.Message);
        Assert.Equal(new Book("42", Title: "kept", Revision: "1"), await GetAsync(view, "42"));
    }

    // An index whose value calls the view fails after the change has run, so the view checks every
    // index before it changes anything.
    [Fact]
    public async Task LeavesTheViewAndItsIndexesAsTheyWereIfTheValueOfAnIndexCallsTheView()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        view.Index(book =>
        {
            if (book.Title == "trap")
            {
                _ = view.GetAsync("42");
            }

            return book.Title;
        });
        Insert(view, "1", new Book("42", Shelf: "left", Title: "kept"));

        Assert.Throws<InvalidOperationException>(() => view.Update(Event("2"), "42", book => book with { Shelf = "right", Title = "trap" }));

        Assert.Equal(new Book("42", "left", "kept", "1"), await GetAsync(view, "42"));
        Assert.Equal(["42"], await IdsOfAsync(byShelf.LookupAsync("left", TestContext.Current.CancellationToken)));
        Assert.Empty(await IdsOfAsync(byShelf.LookupAsync("right", TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void RefusesNullForTheValueOfAnIndex()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => BookView().Index<string>(null!));

        Assert.Equal("valueOf", exception.ParamName);
    }

    // An index that is added later knows the items that are there already.
    [Fact]
    public async Task LooksUpItemsByValue()
    {
        var view = BookView();
        Insert(view, "1", new Book("a", Shelf: "left"));

        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "2", new Book("b", Shelf: "right"));
        Insert(view, "3", new Book("c", Shelf: "left"));

        Assert.Equal(["a", "c"], await IdsOfAsync(byShelf.LookupAsync("left", TestContext.Current.CancellationToken)));
        Assert.Empty(await IdsOfAsync(byShelf.LookupAsync("nowhere", TestContext.Current.CancellationToken)));
    }

    // A value of null stands for the lack of one, such as a book that nobody has borrowed.
    [Fact]
    public async Task LooksUpItemsWithoutAValue()
    {
        var view = BookView();
        var byBorrower = view.Index(book => book.Title == "" ? null : book.Title);
        Insert(view, "1", new Book("a"));
        Insert(view, "2", new Book("b", Title: "jane"));

        Assert.Equal(["a"], await IdsOfAsync(byBorrower.LookupAsync(null, TestContext.Current.CancellationToken)));
        Assert.Equal(1, byBorrower.Update(Event("3"), null, book => book with { Title = "john" }));
        Assert.Empty(await IdsOfAsync(byBorrower.LookupAsync(null, TestContext.Current.CancellationToken)));
        Assert.Equal(1, byBorrower.Delete(Event("4"), "john"));
        Assert.Equal(["b"], await IdsInAsync(view));
    }

    [Fact]
    public async Task FollowsAChangedValue()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("a", Shelf: "left"));

        view.Update(Event("2"), "a", book => book with { Shelf = "right" });

        Assert.Empty(await IdsOfAsync(byShelf.LookupAsync("left", TestContext.Current.CancellationToken)));
        Assert.Equal(["a"], await IdsOfAsync(byShelf.LookupAsync("right", TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task HandsOutWhatAnIndexFindsAsItWasWhenAskedFor()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("a", Shelf: "left"));

        var books = byShelf.LookupAsync("left", TestContext.Current.CancellationToken);
        Insert(view, "2", new Book("b", Shelf: "left"));

        Assert.Equal(["a"], await IdsOfAsync(books));
        Assert.Equal(["a"], await IdsOfAsync(books));
    }

    [Fact]
    public async Task StopsHandingOutWhatAnIndexFindsWhenTheCallerDoes()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("a", Shelf: "left"));
        Insert(view, "2", new Book("b", Shelf: "left"));

        var ids = new List<string>();
        await foreach (var book in byShelf.LookupAsync("left", TestContext.Current.CancellationToken))
        {
            ids.Add(book.Id);
            break;
        }

        Assert.Equal(["a"], ids);
    }

    // The book c has seen a newer event already, so only a is changed.
    [Fact]
    public async Task UpdatesAndDeletesByValue()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("a", Shelf: "left"));
        Insert(view, "2", new Book("b", Shelf: "right"));
        Insert(view, "9", new Book("c", Shelf: "left"));

        Assert.Equal(1, byShelf.Update(Event("5"), "left", book => book with { Title = "left" }));
        Assert.Equal(2, byShelf.Delete(Event("10"), "left"));

        Assert.Empty(await IdsOfAsync(byShelf.LookupAsync("left", TestContext.Current.CancellationToken)));
        Assert.Equal(["b"], await IdsInAsync(view));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForWhatAChangeByValueNeeds()
    {
        var byShelf = BookView().Index(book => book.Shelf);

        Assert.Throws<ArgumentNullException>(() => byShelf.Update<BookShelved>(null!, "left", book => book));
        Assert.Throws<ArgumentNullException>(() => byShelf.Update(Event("1"), "left", null!));
        Assert.Throws<ArgumentNullException>(() => byShelf.Delete<BookShelved>(null!, "left"));
    }

    // An index over a value that changes would otherwise grow by one entry for every value it has
    // ever seen, although none of them finds an item.
    [Fact]
    public void ForgetsAValueOnceNoItemHasIt()
    {
        var view = BookView();
        var byShelf = view.Index(book => book.Shelf);
        Insert(view, "1", new Book("a", Shelf: "new"));
        Insert(view, "2", new Book("b", Shelf: "new"));

        view.Update(Event("3"), "a", book => book with { Shelf = "returned" });
        Assert.Equal(2, byShelf.CountOfValues);

        view.Update(Event("4"), "b", book => book with { Shelf = "returned" });
        Assert.Equal(1, byShelf.CountOfValues);

        view.Delete(Event("5"), "a");
        view.Delete(Event("6"), "b");
        Assert.Equal(0, byShelf.CountOfValues);
    }

    // A query takes the interface rather than the view, so that a view in a database can stand in
    // for the one in memory later on.
    [Fact]
    public async Task FindsAnItemByItsKeyThroughTheInterface()
    {
        static async Task<string?> TitleOfAsync(IKeyedView<string, Book> view, string id) =>
            (await view.GetAsync(id, TestContext.Current.CancellationToken))?.Title;

        var view = BookView();
        Insert(view, "1", new Book("42", Title: "Rendezvous with Rama"));

        Assert.Equal("Rendezvous with Rama", await TitleOfAsync(view, "42"));
        Assert.Null(await TitleOfAsync(view, "23"));
    }

    [Fact]
    public void NamesTheOutcomesInTheOrderOfGo()
    {
        Assert.Equal(["Applied", "Missing", "AlreadyApplied", "Added"], Enum.GetNames<Outcome>());
    }

    [Fact]
    public async Task SetsTheRevisionWithTheGivenFunction()
    {
        var view = new InMemoryView<string, Book>(book => book.Id).RevisionIn((book, revision) => book with { Revision = $"r{revision}" });

        Insert(view, "1", new Book("42"));

        Assert.Equal("r1", (await GetAsync(view, "42")).Revision);
    }

    [Fact]
    public void RefusesNullForTheRevision()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new InMemoryView<string, Book>(book => book.Id).RevisionIn(null!));

        Assert.Equal("setRevision", exception.ParamName);
    }

    [Fact]
    public void RefusesTheRevisionTwice()
    {
        var view = BookView();

        var exception = Assert.Throws<InvalidOperationException>(() => view.RevisionIn((book, _) => book));

        Assert.Equal("The view sets the revision of its items with a function already.", exception.Message);
    }

    [Fact]
    public async Task RefusesASetRevisionThatReturnsNull()
    {
        var view = new InMemoryView<string, Book>(book => book.Id).RevisionIn((_, _) => null!);

        var exception = Assert.Throws<PermanentException>(() => view.Insert(Event("1"), new Book("42")));

        Assert.Equal("The function that sets the revision of an item returned null.", exception.Message);
        Assert.Empty(await IdsInAsync(view));
    }

    private static readonly Dictionary<string, Action<InMemoryView<string, Book>, InMemoryIndex<string, Book, string>>> CallsOf = new()
    {
        ["GetAsync"] = (view, index) => _ = view.GetAsync("42"),
        ["AllAsync"] = (view, index) => _ = view.AllAsync(),
        ["Insert"] = (view, index) => view.Insert(Event("3"), new Book("23")),
        ["Upsert"] = (view, index) => view.Upsert(Event("3"), "23", _ => new Book("23")),
        ["Update"] = (view, index) => view.Update(Event("3"), "42", book => book),
        ["Delete"] = (view, index) => view.Delete(Event("3"), "42"),
        ["UpdateWhere"] = (view, index) => view.UpdateWhere(Event("3"), _ => true, book => book),
        ["DeleteWhere"] = (view, index) => view.DeleteWhere(Event("3"), _ => true),
        ["RevisionIn"] = (view, index) => view.RevisionIn((book, _) => book),
        ["Index"] = (view, index) => view.Index(book => book.Title),
        ["Index.LookupAsync"] = (view, index) => _ = index.LookupAsync("left"),
        ["Index.Update"] = (view, index) => index.Update(Event("3"), "left", book => book),
        ["Index.Delete"] = (view, index) => index.Delete(Event("3"), "left"),
    };

    // The targets of a change, by the key of the item and its shelf. The fixture has a book with
    // the key on the shelf, or none.
    private static readonly Dictionary<string, Target> ViewTargets = new()
    {
        ["on a free key"] = new Target("c", "nowhere"),
        ["on a taken key"] = new Target("a", "left"),
    };

    // Every function that changes a view, applied to a target. Each hands out its outcome, or its
    // count.
    private static readonly Dictionary<string, Func<ViewFixture, Target, Envelope<BookShelved>, object>> ViewChanges = new()
    {
        ["Insert"] = (fixture, target, envelope) => fixture.View.Insert(envelope, new Book(target.Key, Shelf: target.Shelf)),
        ["Upsert"] = (fixture, target, envelope) => fixture.View.Upsert(envelope, target.Key, fixture.Change(target.Key)),
        ["Update"] = (fixture, target, envelope) => fixture.View.Update(envelope, target.Key, fixture.Change(target.Key)),
        ["Delete"] = (fixture, target, envelope) => fixture.View.Delete(envelope, target.Key),
        ["UpdateWhere"] = (fixture, target, envelope) => fixture.View.UpdateWhere(envelope, fixture.IsOn(target.Shelf), fixture.Change(target.Key)),
        ["DeleteWhere"] = (fixture, target, envelope) => fixture.View.DeleteWhere(envelope, fixture.IsOn(target.Shelf)),
        ["Index.Update"] = (fixture, target, envelope) => fixture.ByShelf.Update(envelope, target.Shelf, fixture.Change(target.Key)),
        ["Index.Delete"] = (fixture, target, envelope) => fixture.ByShelf.Delete(envelope, target.Shelf),
    };

    private static InMemoryView<string, Book> BookView() =>
        new InMemoryView<string, Book>(book => book.Id).RevisionIn((book, revision) => book with { Revision = revision });

    private static Envelope<BookShelved> Event(string eventId, int part = 0) =>
        Stored.Envelope("/books", eventId, new BookShelved()) with { Part = part };

    private static void Insert(InMemoryView<string, Book> view, string eventId, Book book) =>
        Assert.Equal(Outcome.Added, view.Insert(Event(eventId), book));

    private static async Task<Book> GetAsync(InMemoryView<string, Book> view, string id) =>
        await view.GetAsync(id, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException($"The book {id} is missing.");

    private static Task<List<string>> IdsInAsync(InMemoryView<string, Book> view) => IdsOfAsync(view.AllAsync(TestContext.Current.CancellationToken));

    private static async Task<List<string>> IdsOfAsync(IAsyncEnumerable<Book> books) =>
        [.. (await books.ToListAsync(TestContext.Current.CancellationToken)).Select(book => book.Id)];

    // Quotes a text as the messages of the kit do, which only escape what is not printable, and the
    // texts of these tests are all printable.
    private static string Quoted(string text) => $"'{text}'";

    private sealed record Target(string Key, string Shelf);

    // A view with an index and two books on different shelves, which records whether a function it
    // handed over ran.
    private sealed class ViewFixture
    {
        public ViewFixture()
        {
            ByShelf = View.Index(book => book.Shelf);
            Insert(View, "1", new Book("a", Shelf: "left", Title: "kept"));
            Insert(View, "2", new Book("b", Shelf: "right", Title: "kept"));
        }

        public InMemoryView<string, Book> View { get; } = BookView();

        public InMemoryIndex<string, Book, string> ByShelf { get; }

        public bool HasRun { get; private set; }

        // Sets the given key, so that Upsert can add an item with it.
        public Func<Book?, Book> Change(string key) => book =>
        {
            HasRun = true;

            return (book ?? new Book(key)) with { Id = key, Title = "changed" };
        };

        public Func<Book, bool> IsOn(string shelf) => book =>
        {
            HasRun = true;

            return book.Shelf == shelf;
        };

        // Everything a change may touch: the items with their revisions, and what the index finds
        // on every shelf.
        public async Task<string> StateAsync()
        {
            var shelves = new Dictionary<string, List<string>>();
            foreach (var shelf in new[] { "left", "right", "nowhere" })
            {
                shelves[shelf] = await IdsOfAsync(ByShelf.LookupAsync(shelf, TestContext.Current.CancellationToken));
            }

            var items = await View.AllAsync(TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

            return JsonSerializer.Serialize(new { Items = items, Shelves = shelves });
        }
    }

    public sealed record Book(string Id, string Shelf = "", string Title = "", string? Revision = null);

    public sealed record BookShelved : IEvent<BookShelved>
    {
        public static string EventType => "io.architecturekit.test.in-memory-view.book-shelved";
    }
}
