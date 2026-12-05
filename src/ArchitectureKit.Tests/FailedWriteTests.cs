using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;
using ClientOutcomeUnknownException = EventSourcingDb.OutcomeUnknownException;
using DatabasePrecondition = EventSourcingDb.Types.Precondition;

namespace ArchitectureKit.Tests;

// How a write that failed is reported, against a database that answers as given. Whether a write
// may have been stored nonetheless is what the client decides, by the same rule in every SDK of
// EventSourcingDB: only a write that never left, or that the database refused, was certainly not
// stored.
public class FailedWriteTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string Subject = "/books/42";

    private static readonly State<Book> _bookState =
        new State<Book>(new Book(null))
            .Evolve<BookAcquired>((book, acquired) => book with { Title = acquired.Title });

    private static readonly Decider<AcquireBook, Book> _acquireBook =
        Decider.For(_bookState, (AcquireBook command, Book _) => [new BookAcquired(command.Title)]);

    [Fact]
    public async Task KeepsItsCategoryIfTheDatabaseCannotBeReachedWhenWriting()
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => throw new InvalidOperationException("The write must not arrive.")))
        {
            IsUnreachable = path => path == FakeDatabase.WriteEventsPath,
        };

        var exception = await Assert.ThrowsAsync<TransientException>(() => ExecuteAsync(fakeDatabase));

        Assert.Equal("Writing to the subject '/books/42' failed.", exception.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, typeof(PermanentException))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(PermanentException))]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(TransientException))]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, typeof(PermanentException))]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(TransientException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(TransientException))]
    public async Task KeepsItsCategoryIfTheDatabaseRefusedItWithAStatus(HttpStatusCode status, Type category)
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.Status(status, "refused")));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteAsync(fakeDatabase));

        Assert.IsType(category, exception);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(status, answer.Status);
        Assert.Equal("refused", answer.Description);
    }

    [Theory]
    [InlineData(ErrorCodes.PreconditionViolated, typeof(ConflictException))]
    [InlineData(ErrorCodes.EventSchemaViolated, typeof(PermanentException))]
    [InlineData(ErrorCodes.SubjectMalformed, typeof(PermanentException))]
    [InlineData(ErrorCodes.ServerShuttingDown, typeof(TransientException))]
    [InlineData(ErrorCodes.CapacityExceeded, typeof(TransientException))]
    [InlineData("https://docs.eventsourcingdb.io/errors/from-a-newer-database", typeof(PermanentException))]
    public async Task KeepsItsCategoryIfTheDatabaseRefusedItWithAnError(string code, Type category)
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.Error(code, "refused")));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => ExecuteAsync(fakeDatabase));

        Assert.IsType(category, exception);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(code, answer.Code);
        Assert.Equal(HttpStatusCode.OK, answer.Status);
    }

    public static TheoryData<string, Func<FakeRequest, HttpResponseMessage>> AnswersThatLeaveTheOutcomeOpen => new()
    {
        { "500", _ => FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error") },
        { "502", _ => FakeDatabase.Status(HttpStatusCode.BadGateway, "bad gateway") },
        { "504", _ => FakeDatabase.Status(HttpStatusCode.GatewayTimeout, "gateway timeout") },
        { "a broken connection", _ => throw new HttpRequestException("The connection was reset.", new IOException("Connection reset by peer.")) },
        { "an answer that is cut off", _ => FakeDatabase.Stream(FakeDatabase.Item("v2", "event", FakeDatabase.HashedEvents(Subject, (BookAcquired.EventType, """{"title":"2001"}"""))[0])) },
    };

    [Theory]
    [MemberData(nameof(AnswersThatLeaveTheOutcomeOpen))]
    public async Task LeavesTheOutcomeUnknownIfTheRequestHasLeftButNoAnswerSaysThatNothingWasWritten(string name, Func<FakeRequest, HttpResponseMessage> answer)
    {
        _ = name;
        var fakeDatabase = new FakeDatabase(Answer(answer));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => ExecuteAsync(fakeDatabase));

        Assert.Equal("The outcome of writing to the subject '/books/42' is unknown, since its events may have been stored.", exception.Message);
        Assert.IsType<ClientOutcomeUnknownException>(exception.InnerException);
    }

    // A proxy in front of the database may answer so after the database has stored the events.
    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task LeavesTheOutcomeUnknownForAnAnswerThatDoesNotComeFromAnEventSourcingDb(HttpStatusCode status)
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.Status(status, "proxy", isFromEventSourcingDb: false)));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => ExecuteAsync(fakeDatabase));

        Assert.Equal(
            "The outcome of writing to the subject '/books/42' is unknown, since the answer does not come from an EventSourcingDB, and its events may have been stored.",
            exception.Message);
    }

    [Fact]
    public async Task KeepsTheFailureOfTheClientReachableWhenTheOutcomeIsUnknown()
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error")));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => ExecuteAsync(fakeDatabase));

        var answer = Assert.IsType<DbApiException>(exception.InnerException?.InnerException);
        Assert.Equal(HttpStatusCode.InternalServerError, answer.Status);
        Assert.Equal("internal server error", answer.Description);
    }

    // A write that has begun is finished, and its result counts, since the events may be stored
    // whatever the caller does.
    [Fact]
    public async Task FinishesAWriteThatHasBegunAlthoughTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var fakeDatabase = new FakeDatabase(Answer(_ =>
        {
            cancellation.Cancel();
            return FakeDatabase.Events(FakeDatabase.HashedEvents(Subject, (BookAcquired.EventType, """{"title":"2001"}""")));
        }));

        var written = await new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, new AcquireBook(Subject, "2001", [Precondition.Unconditionally()]), cancellation.Token);

        Assert.Equal(BookAcquired.EventType, Assert.Single(written).Type);
    }

    [Fact]
    public async Task EndsLoadingFromADatabaseThatDoesNotAnswer()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Store(new SilentDatabase().CreateClient(), Source).LoadAsync(_bookState, Subject, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    [Fact]
    public async Task EndsExecutingAgainstADatabaseThatDoesNotAnswer()
    {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Store(new SilentDatabase().CreateClient(), Source).ExecuteAsync(_acquireBook, new AcquireBook(Subject, "2001", [Precondition.Unconditionally()]), cancellation.Token).WaitAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
    }

    // The client refuses a write with a recursive precondition before it sends it to a database that
    // cannot check it, so it has certainly stored nothing, and only upgrading the database helps.
    [Fact]
    public async Task FailsPermanentlyWithoutSendingAWriteThatTheDatabaseDoesNotSupport()
    {
        var fakeDatabase = new FakeDatabase("v1", request => request.Path == "/api/v1/read-events"
            ? FakeDatabase.Stream()
            : throw new InvalidOperationException("The write must not arrive."));
        var command = new AcquireBook(Subject, "2001", [Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition("/books", new PreconditionOptions(Recursive: true)))]);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, command, TestContext.Current.CancellationToken));

        Assert.IsType<IncompatibleServerException>(exception.InnerException);
        Assert.Equal(["/api/v1/read-events"], fakeDatabase.Requests.Select(request => request.Path));
    }

    [Fact]
    public async Task WritesWithARecursivePreconditionIfTheDatabaseSupportsIt()
    {
        var root = UniqueNames.Subject("books");
        var command = new AcquireBook($"{root}/42", "2001", [Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition(root, new PreconditionOptions(Recursive: true)))]);

        var written = await new Store(database.Client, Source).ExecuteAsync(_acquireBook, command, TestContext.Current.CancellationToken);

        Assert.Single(written);
    }

    // Reads a pristine subject, and answers the write as given.
    private static Func<FakeRequest, HttpResponseMessage> Answer(Func<FakeRequest, HttpResponseMessage> answerWrite)
    {
        return request => request.Path == FakeDatabase.ReadEventsPath ? FakeDatabase.Events([]) : answerWrite(request);
    }

    private static Task<IReadOnlyList<Event>> ExecuteAsync(FakeDatabase fakeDatabase)
    {
        return new Store(fakeDatabase.CreateClient(), Source).ExecuteAsync(_acquireBook, new AcquireBook(Subject, "2001", [Precondition.Unconditionally()]), TestContext.Current.CancellationToken);
    }

    public sealed record Book(string? Title);

    public sealed record AcquireBook(string Subject, string Title, IReadOnlyList<Precondition> Preconditions) : ICommand;

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.failed-write.book-acquired";
    }
}
