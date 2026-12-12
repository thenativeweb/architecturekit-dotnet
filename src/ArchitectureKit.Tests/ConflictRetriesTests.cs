using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

public class ConflictRetriesTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<Book> _bookState =
        new State<Book>(new Book(0, null))
            .Evolve<BookRemarked>((book, _) => book with { Remarks = book.Remarks + 1 })
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader });

    [Fact]
    public async Task DecidesAgainOnAConflictAndWritesThen()
    {
        var subject = UniqueNames.Subject("book");
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 1);

        var written = await Store(retries: 1).ExecuteAsync(decider, Borrow(subject), TestContext.Current.CancellationToken);

        Assert.Single(written);
        Assert.Equal(2, decisions.Count);
    }

    [Fact]
    public async Task DecidesOnTheNewState()
    {
        var subject = UniqueNames.Subject("book");
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 1);

        await Store(retries: 1).ExecuteAsync(decider, Borrow(subject), TestContext.Current.CancellationToken);

        Assert.Equal([new Book(0, null), new Book(1, null)], decisions);
    }

    [Fact]
    public async Task ReportsTheConflictOnceTheRetriesAreUsedUp()
    {
        var subject = UniqueNames.Subject("book");
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: int.MaxValue);

        await Assert.ThrowsAsync<ConflictException>(() => Store(retries: 2).ExecuteAsync(decider, Borrow(subject), TestContext.Current.CancellationToken));

        Assert.Equal(3, decisions.Count);
    }

    // The caller has to learn about a revision it handed over that is outdated, and deciding again
    // would fail the same way.
    [Fact]
    public async Task NeverDecidesAgainOnARevisionTheCallerHandsOver()
    {
        var subject = UniqueNames.Subject("book");
        var first = await WriteAsync(subject, new BookRemarked("First."));
        await WriteAsync(subject, new BookRemarked("Second."));
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 0);

        await Assert.ThrowsAsync<ConflictException>(() => Store(retries: 3).ExecuteAsync(decider, Borrow(subject, Precondition.OnEventId(subject, first.Id)), TestContext.Current.CancellationToken));

        Assert.Single(decisions);
    }

    [Fact]
    public async Task ReportsAnOutdatedRevisionOfTheCallerNextToTheStateReadAtOnceOnlyIfTheDatabaseNamesThePrecondition()
    {
        var subject = UniqueNames.Subject("book");
        var first = await WriteAsync(subject, new BookRemarked("First."));
        await WriteAsync(subject, new BookRemarked("Second."));
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 0);

        await Assert.ThrowsAsync<ConflictException>(() =>
            Store(retries: 3).ExecuteAsync(decider, Borrow(subject, Precondition.OnStateRead(), Precondition.OnEventId(subject, first.Id)), TestContext.Current.CancellationToken));

        await AssertDecidedAgainOnlyIfTheDatabaseDoesNotNameThePreconditionAsync(decisions, retries: 3);
    }

    [Fact]
    public async Task ReportsAPreconditionMadeWithRequireNextToTheStateReadAtOnceOnlyIfTheDatabaseNamesThePrecondition()
    {
        var subject = UniqueNames.Subject("book");
        var other = UniqueNames.Subject("book");
        await WriteAsync(other, new BookRemarked("Not pristine."));
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 0);

        await Assert.ThrowsAsync<ConflictException>(() =>
            Store(retries: 3).ExecuteAsync(decider, Borrow(subject, Precondition.OnStateRead(), Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition(other))), TestContext.Current.CancellationToken));

        await AssertDecidedAgainOnlyIfTheDatabaseDoesNotNameThePreconditionAsync(decisions, retries: 3);
    }

    [Fact]
    public async Task DecidesAgainIfTheStateReadDidNotHoldAmongPreconditionsOnOtherSubjectsThatHold()
    {
        var subject = UniqueNames.Subject("book");
        var other = UniqueNames.Subject("book");
        await WriteAsync(other, new BookRemarked("Populated."));
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: 1);

        await Store(retries: 1).ExecuteAsync(decider, Borrow(subject, Precondition.OnStateRead(), Precondition.OnPopulatedSubject(other)), TestContext.Current.CancellationToken);

        Assert.Equal(2, decisions.Count);
    }

    [Fact]
    public async Task UsesUpTheRetriesIfTheStateReadDoesNotHoldAmongOtherPreconditions()
    {
        var subject = UniqueNames.Subject("book");
        var other = UniqueNames.Subject("book");
        await WriteAsync(other, new BookRemarked("Populated."));
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: int.MaxValue);

        await Assert.ThrowsAsync<ConflictException>(() =>
            Store(retries: 2).ExecuteAsync(decider, Borrow(subject, Precondition.OnStateRead(), Precondition.OnPopulatedSubject(other)), TestContext.Current.CancellationToken));

        Assert.Equal(3, decisions.Count);
    }

    // The details stay readable for the application, which may want to tell the caller which
    // precondition did not hold.
    [Theory]
    [InlineData("""{"precondition":0}""", 4)]
    [InlineData("""{"precondition":1}""", 1)]
    [InlineData("""{"precondition":2}""", 1)]
    [InlineData("{}", 4)]
    [InlineData("""{"precondition":7}""", 4)]
    public async Task DecidesAgainOnlyIfTheDatabaseNamesTheStateReadOrNoPrecondition(string details, int expectedDecisions)
    {
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ReadEventsPath
            ? FakeDatabase.Events([])
            : FakeDatabase.Error(ErrorCodes.PreconditionViolated, "a precondition did not hold", details));
        var decisions = new List<Book>();
        var decider = Interfering(subject: null, decisions, interferences: 0);
        var command = Borrow(
            "/books/42",
            Precondition.OnStateRead(),
            Precondition.OnEventId("/books/42", "0"),
            Precondition.Require(DatabasePrecondition.IsEventQlQueryTruePrecondition("FROM e IN events PROJECT INTO COUNT() == 0")));

        var exception = await Assert.ThrowsAsync<ConflictException>(() =>
            new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { ConflictRetries = 3 }).ExecuteAsync(decider, command, TestContext.Current.CancellationToken));

        Assert.Equal(expectedDecisions, decisions.Count);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(details).RootElement, Assert.NotNull(answer.Details)));
    }

    // A cancellation that arrives with the conflict ends the command with the conflict, rather than
    // deciding again for a caller who no longer waits.
    [Fact]
    public async Task StopsDecidingAgainOnceTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var fakeDatabase = new FakeDatabase(request =>
        {
            if (request.Path == FakeDatabase.ReadEventsPath)
            {
                return FakeDatabase.Events([]);
            }

            cancellation.Cancel();
            return FakeDatabase.Error(ErrorCodes.PreconditionViolated, "a precondition did not hold", """{"precondition":0}""");
        });
        var decisions = new List<Book>();
        var decider = Interfering(subject: null, decisions, interferences: 0);

        await Assert.ThrowsAsync<ConflictException>(() =>
            new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { ConflictRetries = 3 }).ExecuteAsync(decider, Borrow("/books/42"), cancellation.Token));

        Assert.Single(decisions);
    }

    // Its events may have been stored, so writing them again may store them twice.
    [Fact]
    public async Task NeverTriesAWriteAgainWhoseOutcomeIsUnknown()
    {
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ReadEventsPath
            ? FakeDatabase.Events([])
            : FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"));
        var decisions = new List<Book>();
        var decider = Interfering(subject: null, decisions, interferences: 0);

        await Assert.ThrowsAsync<OutcomeUnknownException>(() =>
            new Store(fakeDatabase.CreateClient(), Source, new StoreOptions { ConflictRetries = 3 }).ExecuteAsync(decider, Borrow("/books/42"), TestContext.Current.CancellationToken));

        Assert.Single(decisions);
        Assert.Single(fakeDatabase.Requests, request => request.Path == FakeDatabase.WriteEventsPath);
    }

    [Fact]
    public async Task TakesTheNumberOfRetriesAsItIsWhenTheStoreIsCreated()
    {
        var subject = UniqueNames.Subject("book");
        var decisions = new List<Book>();
        var decider = Interfering(subject, decisions, interferences: int.MaxValue);
        var options = new StoreOptions();
        var store = new Store(database.Client, Source, options);

        options.ConflictRetries = 3;

        await Assert.ThrowsAsync<ConflictException>(() => store.ExecuteAsync(decider, Borrow(subject), TestContext.Current.CancellationToken));
        Assert.Single(decisions);
    }

    [Fact]
    public void RefusesANegativeNumberOfRetries()
    {
        var exception = Assert.Throws<ArgumentException>(() => new Store(database.Client, Source, new StoreOptions { ConflictRetries = -1 }));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option ConflictRetries needs a number of retries that is not negative, not -1.", exception.Message);
    }

    private Store Store(int retries) => new(database.Client, Source, new StoreOptions { ConflictRetries = retries });

    // A decider that records the state it decides on, and writes to the subject before it returns
    // for as many decisions as given, as if someone else was faster.
    private Decider<BorrowBook, Book> Interfering(string? subject, List<Book> decisions, int interferences)
    {
        return Decider.For(_bookState, async (BorrowBook command, Book book, CancellationToken _) =>
        {
            lock (decisions)
            {
                decisions.Add(book);
            }

            if (subject is not null && decisions.Count <= interferences)
            {
                await WriteAsync(subject, new BookRemarked("Someone else was faster."));
            }

            return (IReadOnlyList<IEvent>)[new BookBorrowed(command.Reader)];
        });
    }

    private static BorrowBook Borrow(string subject, params Precondition[] preconditions) =>
        new(subject, "jane", preconditions.Length == 0 ? [Precondition.OnStateRead()] : preconditions);

    // A database that offers the v2 API names the precondition that did not hold, so a command that
    // declares OnStateRead besides another one is decided once, since deciding again would fail the
    // same way. One that offers just the v1 API, such as EventSourcingDB 1.2.0, does not, so then
    // the command is decided again until the retries are used up, as the documentation says.
    private async Task AssertDecidedAgainOnlyIfTheDatabaseDoesNotNameThePreconditionAsync(List<Book> decisions, int retries)
    {
        if (await database.OffersJustTheV1ApiAsync())
        {
            Assert.Equal(retries + 1, decisions.Count);

            return;
        }

        Assert.Single(decisions);
    }

    private async Task<Event> WriteAsync(string subject, IEvent @event)
    {
        var written = await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))],
            token: CancellationToken.None);

        return written[0];
    }

    public sealed record Book(int Remarks, string? Reader);

    public sealed record BorrowBook(string Subject, string Reader, IReadOnlyList<Precondition> Preconditions) : ICommand;

    public sealed record BookRemarked(string Remark) : IEvent<BookRemarked>
    {
        public static string EventType => "io.architecturekit.test.conflict-retries.book-remarked";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.conflict-retries.book-borrowed";
    }
}
