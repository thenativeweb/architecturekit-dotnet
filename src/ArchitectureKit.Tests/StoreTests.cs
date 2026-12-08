using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StoreTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<Book> _bookState =
        new State<Book>(new Book(null, null, 0))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Borrowings = book.Borrowings + 1 })
            .Evolve<BookReturned>((book, _) => book with { Reader = null });

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var store = new Store(database.Client, Source);

        Assert.Throws<ArgumentNullException>(() => new Store(null!, Source));
        Assert.Throws<ArgumentNullException>(() => new Store(database.Client, null!));
        Assert.Throws<ArgumentNullException>(() => { _ = store.LoadAsync<Book>(null!, "/books/42", TestContext.Current.CancellationToken); });
        Assert.Throws<ArgumentNullException>(() => { _ = store.LoadAsync(_bookState, null!, TestContext.Current.CancellationToken); });
    }

    [Fact]
    public async Task LoadsTheStateOfASubjectFromItsEvents()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("2001 - A Space Odyssey"), new BookBorrowed("jane"), new BookReturned(), new BookBorrowed("john"));

        var book = await new Store(database.Client, Source).LoadAsync(_bookState, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book("2001 - A Space Odyssey", "john", 2), book);
    }

    [Fact]
    public async Task LoadsAPristineSubjectAsTheInitialValue()
    {
        var book = await new Store(database.Client, Source).LoadAsync(_bookState, UniqueNames.Subject("book"), TestContext.Current.CancellationToken);

        Assert.Equal(new Book(null, null, 0), book);
    }

    [Fact]
    public async Task LoadsASubjectWithAnIgnoredEvent()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("Rendezvous with Rama"), new BookRemarked("A classic."));
        var state = new State<Book>(new Book(null, null, 0))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Ignore<BookRemarked>();

        var book = await new Store(database.Client, Source).LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book("Rendezvous with Rama", null, 0), book);
    }

    // A command acts on one subject, so the events of the subjects below it belong to others.
    [Fact]
    public async Task ReadsOnlyTheSubjectItselfNotTheSubjectsBelowIt()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("Childhood's End"));
        await WriteAsync($"{subject}/copies/1", new BookBorrowed("jane"));

        var book = await new Store(database.Client, Source).LoadAsync(_bookState, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book("Childhood's End", null, 0), book);
    }

    // An unexpected event type in the stream of a subject points to a wrong subject or a missing
    // rule, which skipping it would hide.
    [Fact]
    public async Task FailsPermanentlyOnAnEventTheStateHasNoRuleFor()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("Imperial Earth"), new BookRemarked("Signed."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(database.Client, Source).LoadAsync(_bookState, subject, TestContext.Current.CancellationToken));

        Assert.Equal($"The state 'ArchitectureKit.Tests.StoreTests.Book' has no rule for the event type '{BookRemarked.EventType}' on the subject '{subject}'.", exception.Message);
    }

    [Fact]
    public async Task ReadsFromTheLatestEventOfThatType()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("The Fountains of Paradise"), new BookBorrowed("jane"), new BookAcquired("The Songs of Distant Earth"), new BookBorrowed("john"));
        var state = new State<Book>(new Book(null, null, 0))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Borrowings = book.Borrowings + 1 })
            .FromLatest<BookAcquired>();

        var book = await new Store(database.Client, Source).LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book("The Songs of Distant Earth", "john", 1), book);
    }

    [Fact]
    public async Task ReadsEverythingIfTheTypeIsMissing()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookBorrowed("jane"), new BookBorrowed("john"));
        var state = new State<Book>(new Book(null, null, 0))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Borrowings = book.Borrowings + 1 })
            .FromLatest<BookAcquired>();

        var book = await new Store(database.Client, Source).LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book(null, "john", 2), book);
    }

    [Fact]
    public async Task RunsTheUpcastersOnTheEventsItReads()
    {
        const string bookLent = "io.architecturekit.test.store.book-lent";
        var subject = UniqueNames.Subject("book");
        await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, bookLent, JsonSerializer.SerializeToElement(new { borrower = "jane" }))],
            token: TestContext.Current.CancellationToken);
        var upcasters = new Upcasters().Upcast(bookLent, @event =>
            [@event with { Type = BookBorrowed.EventType, Data = new JsonObject { ["reader"] = @event.Data["borrower"]?.DeepClone() } }]);
        var state = new State<Book>(new Book(null, null, 0))
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Borrowings = book.Borrowings + 1 })
            .UpcastWith(upcasters);

        var book = await new Store(database.Client, Source).LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Equal(new Book(null, "jane", 1), book);
    }

    [Fact]
    public async Task LeavesTheInitialValueUnchanged()
    {
        var subject = UniqueNames.Subject("shelf");
        await WriteAsync(subject, new BookAcquired("2010 - Odyssey Two"));
        var initial = new Shelf(new Dictionary<string, int>());
        var state = ShelfState(initial);
        var store = new Store(database.Client, Source);

        var first = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);
        var second = await store.LoadAsync(state, subject, TestContext.Current.CancellationToken);

        Assert.Empty(initial.Copies);
        Assert.Equal(1, first.Copies["2010 - Odyssey Two"]);
        Assert.Equal(1, second.Copies["2010 - Odyssey Two"]);
    }

    // The second subject has no events, so loading it shows the initial value, and so does the
    // command on it, which would be refused if the initial value held the book already.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeavesTheInitialValueUnchangedWhenExecuting(bool isCached)
    {
        var store = new Store(database.Client, Source, new StoreOptions { MaxCachedSubjects = isCached ? 10 : 0 });
        var initial = new Shelf(new Dictionary<string, int>());
        var state = ShelfState(initial);
        var first = UniqueNames.Subject("shelf");
        var second = UniqueNames.Subject("shelf");

        await store.ExecuteAsync(ShelveOnce(state), new ShelveBook(first, "2010 - Odyssey Two"), TestContext.Current.CancellationToken);
        Assert.Equal(1, (await store.LoadAsync(state, first, TestContext.Current.CancellationToken)).Copies["2010 - Odyssey Two"]);

        Assert.Empty((await store.LoadAsync(state, second, TestContext.Current.CancellationToken)).Copies);
        await store.ExecuteAsync(ShelveOnce(state), new ShelveBook(second, "2010 - Odyssey Two"), TestContext.Current.CancellationToken);

        Assert.Equal(1, (await store.LoadAsync(state, second, TestContext.Current.CancellationToken)).Copies["2010 - Odyssey Two"]);
        Assert.Empty(initial.Copies);
    }

    // A state built anew for every command is the same state for the cache, as long as the initial
    // value that the cache keeps of the first one is not changed. Otherwise the later ones would be
    // refused as other states of the same type on the same subject.
    [Fact]
    public async Task LeavesTheInitialValueThatTheCacheKeepsUnchanged()
    {
        var store = new Store(database.Client, Source, new StoreOptions { MaxCachedSubjects = 10 });
        var subject = UniqueNames.Subject("shelf");

        foreach (var title in new[] { "2001 - A Space Odyssey", "2010 - Odyssey Two", "2061 - Odyssey Three" })
        {
            await store.ExecuteAsync(ShelveOnce(ShelfState(new Shelf(new Dictionary<string, int>()))), new ShelveBook(subject, title), TestContext.Current.CancellationToken);
        }

        var shelf = await store.LoadAsync(ShelfState(new Shelf(new Dictionary<string, int>())), subject, TestContext.Current.CancellationToken);
        Assert.Equal(["2001 - A Space Odyssey", "2010 - Odyssey Two", "2061 - Odyssey Three"], shelf.Copies.Keys.Order());
    }

    // A state that would change its initial value fails before anything is read, so that the
    // mistake shows on the first try, whether the database is reachable or not.
    [Fact]
    public async Task RefusesAnInitialValueThatHoldsDataThatCanBeChangedWithoutACloneFunctionBeforeReading()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "unavailable"));
        var state = new State<Shelf>(new Shelf(new Dictionary<string, int>()))
            .Ignore<BookAcquired>();

        await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(state, "/shelves/1", TestContext.Current.CancellationToken));

        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task RefusesAnInitialValueThatHoldsDataThatCanBeChangedWithoutACloneFunctionBeforeReadingWhenExecuting()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "unavailable"));
        var state = new State<Shelf>(new Shelf(new Dictionary<string, int>()))
            .Ignore<BookAcquired>();

        await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(ShelveOnce(state), new ShelveBook("/shelves/1", "2001"), TestContext.Current.CancellationToken));

        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task ReportsTheCancellationOfTheCaller()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).LoadAsync(_bookState, "/books/42", cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the subject '/books/42' was canceled.", exception.Message);
    }

    // A state built from part of the history looks like a state built from all of it.
    [Fact]
    public async Task FailsRatherThanHandingOutPartOfTheStateIfCanceledHalfwayThroughLoading()
    {
        var subject = UniqueNames.Subject("book");
        await WriteAsync(subject, new BookAcquired("2001 - A Space Odyssey"), new BookBorrowed("jane"), new BookReturned());
        using var cancellation = new CancellationTokenSource();
        var state = new State<Book>(new Book(null, null, 0))
            .Evolve<BookAcquired>((book, acquired) =>
            {
                cancellation.Cancel();
                return book with { Title = acquired.Title };
            })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader, Borrowings = book.Borrowings + 1 })
            .Evolve<BookReturned>((book, _) => book with { Reader = null });

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Store(database.Client, Source).LoadAsync(state, subject, cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, typeof(PermanentException))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(PermanentException))]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, typeof(PermanentException))]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(TransientException))]
    [InlineData(HttpStatusCode.InternalServerError, typeof(TransientException))]
    [InlineData(HttpStatusCode.BadGateway, typeof(TransientException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(TransientException))]
    [InlineData(HttpStatusCode.GatewayTimeout, typeof(TransientException))]
    public async Task SortsTheFailureOfAReadByTheStatusOfTheAnswer(HttpStatusCode status, Type category)
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(status, "refused"));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));

        Assert.IsType(category, exception);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(status, answer.Status);
        Assert.Equal("refused", answer.Description);
    }

    // Reading has no preconditions, so a 409 refuses the request like any other status does.
    [Theory]
    [InlineData("state conflict")]
    [InlineData("schema conflict")]
    public async Task SortsA409AsPermanentWhenReading(string description)
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.Conflict, description));

        await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task NamesARejectedApiToken()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.Unauthorized, "unauthorized"));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));

        Assert.Equal("Reading the subject '/books/42' failed, since the database rejected the API token.", exception.Message);
    }

    // A proxy in front of the database may answer on its own while the database restarts. This also
    // keeps the kit in line with how the client reports such an answer.
    [Fact]
    public async Task TreatsAnAnswerThatDoesNotComeFromAnEventSourcingDbAsTransient()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.BadGateway, "bad gateway", isFromEventSourcingDb: false));

        var exception = await Assert.ThrowsAsync<TransientException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));

        Assert.Equal("Reading the subject '/books/42' failed, since the answer does not come from an EventSourcingDB.", exception.Message);
    }

    [Fact]
    public async Task SortsAFailureOfTheV2ApiByItsCodeWhenReading()
    {
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Error(ErrorCodes.IndexesRebuilding, "the indexes are being rebuilt"));

        var exception = await Assert.ThrowsAsync<TransientException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));

        Assert.Equal(ErrorCodes.IndexesRebuilding, Assert.IsType<DbApiException>(exception.InnerException).Code);
    }

    // A database that offers just the v1 API reports an error within a stream with the status 200
    // and without a code, and only when reading is disturbed, for example while it shuts down.
    [Fact]
    public async Task SortsAnErrorWithinAStreamOfTheV1ApiAsTransient()
    {
        var events = FakeDatabase.HashedEvents("/books/42", (BookAcquired.EventType, """{"title":"2061 - Odyssey Three"}"""));
        var fakeDatabase = new FakeDatabase("v1", _ => FakeDatabase.Stream(
            FakeDatabase.Item("v1", "event", events[0]),
            FakeDatabase.Item("v1", "error", """{"error":"the server is shutting down"}""")));

        await Assert.ThrowsAsync<TransientException>(() => new Store(fakeDatabase.CreateClient(), Source).LoadAsync(_bookState, "/books/42", TestContext.Current.CancellationToken));
    }

    private async Task WriteAsync(string subject, params IEvent[] events)
    {
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);
    }

    // A shelf counts the copies of every book in a dictionary, which its rule changes in place, so
    // the state needs a Clone function.
    private static State<Shelf> ShelfState(Shelf initial) =>
        new State<Shelf>(initial)
            .Evolve<BookAcquired>((shelf, acquired) =>
            {
                shelf.Copies[acquired.Title] = shelf.Copies.GetValueOrDefault(acquired.Title) + 1;
                return shelf;
            })
            .Clone(shelf => new Shelf(new Dictionary<string, int>(shelf.Copies)));

    // Shelves a book only if the shelf does not hold it yet.
    private static Decider<ShelveBook, Shelf> ShelveOnce(State<Shelf> state) =>
        Decider.For(state, (ShelveBook command, Shelf shelf) =>
            shelf.Copies.ContainsKey(command.Title)
                ? throw new DomainException($"The book '{command.Title}' is on the shelf already.")
                : (IReadOnlyList<IEvent>)[new BookAcquired(command.Title)]);

    public sealed record Book(string? Title, string? Reader, int Borrowings);

    public sealed record Shelf(Dictionary<string, int> Copies);

    public sealed record ShelveBook(string Subject, string Title) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.Unconditionally()];
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.store.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.store.book-borrowed";
    }

    public sealed record BookReturned : IEvent<BookReturned>
    {
        public static string EventType => "io.architecturekit.test.store.book-returned";
    }

    public sealed record BookRemarked(string Remark) : IEvent<BookRemarked>
    {
        public static string EventType => "io.architecturekit.test.store.book-remarked";
    }
}
