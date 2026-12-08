using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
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

    // A database that offers just the v1 API refuses a write with a status, which the client takes
    // for a refusal for more statuses than it does for a database that offers the v2 API.
    public static TheoryData<string, HttpStatusCode, string, Type> RefusalsOfADatabaseThatOffersJustTheV1Api
    {
        get
        {
            (HttpStatusCode Status, string Reason, Type Category)[] refusals =
            [
                (HttpStatusCode.BadRequest, "bad request", typeof(PermanentException)),
                (HttpStatusCode.Unauthorized, "unauthorized", typeof(PermanentException)),
                (HttpStatusCode.Forbidden, "forbidden", typeof(PermanentException)),
                (HttpStatusCode.NotFound, "not found", typeof(PermanentException)),
                (HttpStatusCode.Conflict, "state conflict: precondition failed", typeof(ConflictException)),
                (HttpStatusCode.Conflict, "schema conflict: event does not match", typeof(PermanentException)),
                (HttpStatusCode.RequestEntityTooLarge, "too large", typeof(PermanentException)),
                (HttpStatusCode.UnsupportedMediaType, "unsupported", typeof(PermanentException)),
                (HttpStatusCode.UnprocessableEntity, "unprocessable", typeof(PermanentException)),
                (HttpStatusCode.TooManyRequests, "slow down", typeof(TransientException)),
                (HttpStatusCode.ServiceUnavailable, "server is shutting down", typeof(TransientException)),
                (HttpStatusCode.InsufficientStorage, "insufficient storage", typeof(TransientException)),
            ];

            var data = new TheoryData<string, HttpStatusCode, string, Type>();
            foreach (var write in Writes)
            {
                foreach (var (status, reason, category) in refusals)
                {
                    data.Add(write, status, reason, category);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RefusalsOfADatabaseThatOffersJustTheV1Api))]
    public async Task KeepsItsCategoryIfADatabaseThatOffersJustTheV1ApiRefusedItWithAStatus(string write, HttpStatusCode status, string reason, Type category)
    {
        var fakeDatabase = new FakeDatabase("v1", Answer("v1", _ => FakeDatabase.Status(status, reason)));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => WriteAsync(write, fakeDatabase.CreateClient()));

        Assert.IsType(category, exception);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(status, answer.Status);
        Assert.Equal(reason, answer.Description);
    }

    // The status alone tells that the database refused the write, so the text that describes the
    // refusal does not have to arrive. The client then keeps the status with an empty description,
    // and the failure to read the text as its inner exception. The text breaks off within the
    // process rather than on a connection served on Kestrel, since aborting a connection may drop
    // what was sent before, so that the client would sometimes not even get the status.
    [Theory]
    [MemberData(nameof(WritesData))]
    public async Task KeepsItsCategoryIfTheTextOfARefusalWithAStatusBreaksOff(string write)
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.StatusWhoseTextBreaksOff(HttpStatusCode.BadRequest, "refu")));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => WriteAsync(write, fakeDatabase.CreateClient()));

        Assert.Equal("Writing to the subject '/books/42' failed.", exception.Message);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.BadRequest, answer.Status);
        Assert.Equal(string.Empty, answer.Description);
        var readFailure = Assert.IsType<HttpRequestException>(answer.InnerException);
        Assert.IsType<IOException>(readFailure.InnerException);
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

    // A database that offers just the v1 API answers a write with the written events as an array,
    // as in the Go and Rust ports.
    [Theory]
    [MemberData(nameof(WritesData))]
    public async Task LeavesTheOutcomeUnknownIfTheAnswerCannotBeDecoded(string write)
    {
        var fakeDatabase = new FakeDatabase("v1", Answer("v1", _ => FakeDatabase.Stream("""{"these are":"no events"}""")));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => WriteAsync(write, fakeDatabase.CreateClient()));

        Assert.Equal("The outcome of writing to the subject '/books/42' is unknown, since its events may have been stored.", exception.Message);
        var clientOutcomeUnknown = Assert.IsType<ClientOutcomeUnknownException>(exception.InnerException);
        Assert.IsType<JsonException>(clientOutcomeUnknown.InnerException);
    }

    // The client reports a write as certainly not stored only if it could not connect, by the same
    // rule in every SDK of EventSourcingDB, so a request that was cut off after connecting, but
    // before all of it was sent, leaves the outcome open, although the database cannot have stored
    // it. The event is too large to be sent completely before the database hangs up.
    [Theory]
    [MemberData(nameof(WritesData))]
    public async Task LeavesTheOutcomeUnknownIfTheDatabaseHungUpWhileTheWriteWasSent(string write)
    {
        await using var servedDatabase = await ServedDatabase.StartAsync(
            new FakeDatabase(Answer(_ => throw new InvalidOperationException("The write must not arrive."))),
            context =>
            {
                if (context.Request.Path != FakeDatabase.WriteEventsPath)
                {
                    return Task.FromResult(false);
                }

                context.Abort();
                return Task.FromResult(true);
            });

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => WriteAsync(write, ServedDatabase.CreateClient(servedDatabase), title: new string('x', 16 << 20)));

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

    public static TheoryData<string, HttpStatusCode> WritesThatAProxyAnswers
    {
        get
        {
            var data = new TheoryData<string, HttpStatusCode>();
            foreach (var write in Writes)
            {
                // A proxy that reports success is no EventSourcingDB to the client either.
                foreach (var status in new[] { HttpStatusCode.BadGateway, HttpStatusCode.OK })
                {
                    data.Add(write, status);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(WritesThatAProxyAnswers))]
    public async Task KeepsTheFailureOfTheClientReachableWhenAnAnswerThatDoesNotComeFromAnEventSourcingDbLeavesTheOutcomeUnknown(string write, HttpStatusCode status)
    {
        var fakeDatabase = new FakeDatabase(Answer(_ => FakeDatabase.Status(status, "proxy", isFromEventSourcingDb: false)));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => WriteAsync(write, fakeDatabase.CreateClient()));

        var clientOutcomeUnknown = Assert.IsType<ClientOutcomeUnknownException>(exception.InnerException);
        var notEventSourcingDb = Assert.IsType<InvalidOperationException>(clientOutcomeUnknown.InnerException);
        Assert.Equal("Server must be EventSourcingDB.", notEventSourcingDb.Message);
    }

    public static TheoryData<string, HttpStatusCode> WritesThatAProxyRedirects
    {
        get
        {
            var data = new TheoryData<string, HttpStatusCode>();
            foreach (var write in Writes)
            {
                foreach (var status in new[] { HttpStatusCode.MovedPermanently, HttpStatusCode.Found, HttpStatusCode.SeeOther })
                {
                    data.Add(write, status);
                }
            }

            return data;
        }
    }

    // The HttpClient follows 301, 302, and 303 with a GET, which the database refuses before
    // writing. A database that offers just the v1 API answers so, as in the Go and Rust ports,
    // since the client takes every 4xx of it for a refusal.
    [Theory]
    [MemberData(nameof(WritesThatAProxyRedirects))]
    public async Task FollowsARedirectOfAProxyAsTheClientDoes(string write, HttpStatusCode status)
    {
        const string movedPath = "/moved/write-events";
        await using var servedDatabase = await ServedDatabase.StartAsync(new FakeDatabase("v1", Answer("v1", request => request.Path switch
        {
            "/api/v1/write-events" => Redirect(status, movedPath),
            movedPath when request.Method == "POST" => FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"),
            movedPath => FakeDatabase.Status(HttpStatusCode.MethodNotAllowed, "method not allowed"),
            _ => throw new InvalidOperationException($"There is nothing at '{request.Path}'."),
        })));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => WriteAsync(write, ServedDatabase.CreateClient(servedDatabase)));

        Assert.Equal("Writing to the subject '/books/42' failed.", exception.Message);
        var answer = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, answer.Status);
    }

    public static TheoryData<string, HttpStatusCode> WritesThatAProxyRedirectsWithTheirBody
    {
        get
        {
            var data = new TheoryData<string, HttpStatusCode>();
            foreach (var write in Writes)
            {
                foreach (var status in new[] { HttpStatusCode.TemporaryRedirect, HttpStatusCode.PermanentRedirect })
                {
                    data.Add(write, status);
                }
            }

            return data;
        }
    }

    // The HttpClient follows 307 and 308 with the same request, which would send the body of the
    // write a second time, so whether the database stored the events is unknown, as in the Go and
    // Rust ports. There the cause is the redirect of the proxy, which does not come from an
    // EventSourcingDB, since their clients hand it out rather than following it. The .NET client
    // follows it, but refuses to send the body a second time, so that the write cannot be stored
    // twice, and so the cause is its refusal, and the write never arrives where it is redirected to.
    [Theory]
    [MemberData(nameof(WritesThatAProxyRedirectsWithTheirBody))]
    public async Task LeavesTheOutcomeUnknownWhenAProxyRedirectsAWriteWithItsBody(string write, HttpStatusCode status)
    {
        const string movedPath = "/moved/write-events";
        var redirectedWrites = 0;
        HttpResponseMessage Redirected()
        {
            Interlocked.Increment(ref redirectedWrites);
            return FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error");
        }

        await using var servedDatabase = await ServedDatabase.StartAsync(new FakeDatabase("v1", Answer("v1", request => request.Path switch
        {
            "/api/v1/write-events" => Redirect(status, movedPath),
            movedPath => Redirected(),
            _ => throw new InvalidOperationException($"There is nothing at '{request.Path}'."),
        })));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => WriteAsync(write, ServedDatabase.CreateClient(servedDatabase)));

        Assert.Equal("The outcome of writing to the subject '/books/42' is unknown, since its events may have been stored.", exception.Message);
        var clientOutcomeUnknown = Assert.IsType<ClientOutcomeUnknownException>(exception.InnerException);
        Assert.IsType<NotSupportedException>(clientOutcomeUnknown.InnerException);
        Assert.Equal(0, Volatile.Read(ref redirectedWrites));
    }

    // The client ends a request on which nothing has arrived for its stall timeout. A write that
    // waits that long for its answer has left, so whether the database stored the events is
    // unknown.
    [Theory]
    [MemberData(nameof(WritesData))]
    public async Task LeavesTheOutcomeUnknownIfTheAnswerStalls(string write)
    {
        await using var servedDatabase = await ServedDatabase.StartAsync(
            new FakeDatabase(Answer(_ => throw new InvalidOperationException("The write must not arrive."))),
            async context =>
            {
                if (context.Request.Path != FakeDatabase.WriteEventsPath)
                {
                    return false;
                }

                // The client goes away once its stall timeout has run out.
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), context.RequestAborted);
                }
                catch (OperationCanceledException)
                {
                }

                return true;
            });
        var client = ServedDatabase.CreateClient(servedDatabase, new ClientOptions { StallTimeout = TimeSpan.FromMilliseconds(200) });

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() => WriteAsync(write, client));

        var clientOutcomeUnknown = Assert.IsType<ClientOutcomeUnknownException>(exception.InnerException);
        Assert.IsType<ConnectionStalledException>(clientOutcomeUnknown.InnerException);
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

    // The database the tests run against decides which way this goes, as in the Go and Rust ports:
    // one that offers the v2 API writes, and one that offers just the v1 API, such as
    // EventSourcingDB 1.2.0, fails permanently without the write being sent, since the client
    // cannot hand it the recursive precondition.
    [Theory]
    [MemberData(nameof(WritesData))]
    public async Task WritesWithARecursivePreconditionOnlyIfTheDatabaseSupportsIt(string write)
    {
        var root = UniqueNames.Subject("books");
        var subject = $"{root}/42";
        var recursivelyPristine = Precondition.Require(DatabasePrecondition.IsSubjectPristinePrecondition(root, new PreconditionOptions(Recursive: true)));

        if (await OffersJustTheV1ApiAsync())
        {
            var exception = await Assert.ThrowsAsync<PermanentException>(() => WriteAsync(write, database.Client, subject, recursivelyPristine));

            Assert.Equal($"Writing to the subject '{subject}' failed, since the database does not support what the request needs, and has to be upgraded.", exception.Message);
            Assert.IsType<IncompatibleServerException>(exception.InnerException);
            Assert.Empty(await ReadAsync(subject));

            return;
        }

        Assert.Single(await WriteAsync(write, database.Client, subject, recursivelyPristine));
        Assert.Single(await ReadAsync(subject));
    }

    // The two ways the kit writes, which fail alike.
    private static readonly string[] Writes = ["Execute", "Write"];

    public static TheoryData<string> WritesData => new(Writes);

    // Reads a pristine subject, and answers the write as given.
    private static Func<FakeRequest, HttpResponseMessage> Answer(Func<FakeRequest, HttpResponseMessage> answerWrite) => Answer("v2", answerWrite);

    private static Func<FakeRequest, HttpResponseMessage> Answer(string apiVersion, Func<FakeRequest, HttpResponseMessage> answerWrite)
    {
        var readEventsPath = apiVersion == "v1" ? "/api/v1/read-events" : FakeDatabase.ReadEventsPath;

        return request => request.Path == readEventsPath ? FakeDatabase.Events(apiVersion, []) : answerWrite(request);
    }

    private static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location, UriKind.Relative);

        return response;
    }

    // Writes one event to the subject in one of the two ways the kit writes: Execute, with a
    // decider that decides on it, or Write.
    private static Task<IReadOnlyList<Event>> WriteAsync(string write, IClient client, string subject = Subject, Precondition? precondition = null, string title = "2001")
    {
        var store = new Store(client, Source);
        Precondition[] preconditions = [precondition ?? Precondition.Unconditionally()];

        return write switch
        {
            "Execute" => store.ExecuteAsync(_acquireBook, new AcquireBook(subject, title, preconditions), TestContext.Current.CancellationToken),
            "Write" => store.WriteAsync([new EventOn(subject, new BookAcquired(title))], preconditions, TestContext.Current.CancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(write), write, "There is no such way to write."),
        };
    }

    // Tells the APIs apart by how the database refuses an event for a malformed subject, as the Go
    // and Rust ports do: one that offers the v2 API names every error with a code, while one that
    // offers just the v1 API reports this one without a code. The event is written past the
    // store, so that nothing of the kit decides.
    private async Task<bool> OffersJustTheV1ApiAsync()
    {
        var exception = await Assert.ThrowsAsync<DbApiException>(() => database.Client.WriteEventsAsync(
            [new EventCandidate(Source, "malformed", BookAcquired.EventType, JsonSerializer.SerializeToElement(new BookAcquired("2001"), JsonFormat.Options))],
            token: TestContext.Current.CancellationToken));

        return string.IsNullOrEmpty(exception.Code);
    }

    private async Task<IReadOnlyList<Event>> ReadAsync(string subject)
    {
        return await database.Client
            .ReadEventsAsync(subject, new ReadEventsOptions(Recursive: false), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);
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
