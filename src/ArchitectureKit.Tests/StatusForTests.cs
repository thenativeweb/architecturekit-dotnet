using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using ArchitectureKit.Testing;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class StatusForTests
{
    private const string Source = "https://architecturekit.test";

    public static TheoryData<Exception?, int> Categories => new()
    {
        { null, 200 },
        { new UnauthorizedException(), 401 },
        { new ForbiddenException(), 403 },
        { new RequestTooLargeException(), 413 },
        { new UnsupportedMediaTypeException(), 415 },
        { new MalformedRequestException(), 400 },
        { new NotFoundException(), 404 },
        { new NoItemsException(), 404 },
        { new DomainException("The book is already borrowed."), 422 },
        { new ConflictException(), 409 },
        { new TransientException(), 503 },
        { new PermanentException(), 500 },
        { new UnverifiedException(), 500 },
        { new OutcomeUnknownException(), 500 },
        { NotCaughtUpException.TimedOut(TimeSpan.FromSeconds(5)), 500 },
        { new NotARevisionException("abc"), 400 },
        { new EmptyRangeException(), 400 },
        { new TooManyItemsException(), 500 },
        { new InvalidOperationException("Who knows."), 500 },

        // A caller who went away.
        { new OperationCanceledException(), 499 },

        // A deadline that ran out.
        { new TimeoutException(), 503 },
    };

    [Theory]
    [MemberData(nameof(Categories))]
    public void MapsEveryCategory(Exception? exception, int status)
    {
        Assert.Equal(status, HttpApi.StatusFor(exception));
    }

    // A conflict is transient, so the order of the cases decides. 409 says more than 503, hence it
    // has to win.
    [Fact]
    public void PrefersAConflictOverItsCategory()
    {
        Assert.IsAssignableFrom<TransientException>(new ConflictException());
        Assert.Equal(409, HttpApi.StatusFor(new ConflictException()));
    }

    // Trying again may store the events of the write twice, so neither 409 nor 503 may win, and
    // nor may 499, which is not logged.
    [Theory]
    [InlineData("conflict")]
    [InlineData("transient")]
    [InlineData("a caller who went away")]
    [InlineData("a deadline that ran out")]
    [InlineData("permanent")]
    [InlineData("not a revision")]
    [InlineData("an empty range")]
    public void MapsAnUnknownOutcomeTo500AlsoIfItComesWithAStatusThatInvitesTryingAgain(string kind)
    {
        foreach (var exception in Together(kind, inner => inner is null ? new OutcomeUnknownException() : new OutcomeUnknownException("The outcome of writing '/notes/1' is unknown.", inner)))
        {
            Assert.Equal(500, HttpApi.StatusFor(exception));
        }
    }

    // The write has succeeded, so trying again stores its events twice, and neither 409 nor 503
    // may win, and nor may 499, which is not logged.
    [Theory]
    [InlineData("conflict")]
    [InlineData("transient")]
    [InlineData("a caller who went away")]
    [InlineData("a deadline that ran out")]
    [InlineData("permanent")]
    [InlineData("not a revision")]
    [InlineData("an empty range")]
    [InlineData("an outcome that is unknown")]
    public void MapsAViewThatDidNotCatchUpTo500AlsoIfItComesWithAStatusThatInvitesTryingAgain(string kind)
    {
        foreach (var exception in Together(kind, inner => inner is null ? NotCaughtUpException.TimedOut(TimeSpan.FromSeconds(5)) : NotCaughtUpException.ViewFailed(inner)))
        {
            Assert.Equal(500, HttpApi.StatusFor(exception));
        }
    }

    [Fact]
    public async Task MapsWhatWaitForWrittenThrowsOnceTheTimeHasRunOutTo500RatherThanTo503()
    {
        var view = new InMemoryView<string, string>(item => item);
        Event[] written = [Stored.Event("/notes/1", "7", new NoteTaken("Hello"))];

        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            view.WaitForWrittenAsync(written, TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken));

        Assert.Equal(500, HttpApi.StatusFor(exception));
    }

    // A value that is not a revision, or bounds that leave no room for an event, were handed over,
    // usually from the request, while one that is permanent as well is an ID or bounds that the
    // server stored or made itself.
    [Theory]
    [InlineData("not a revision")]
    [InlineData("an empty range")]
    public void MapsAValueThatIsNotARevisionOrAnEmptyRangeTo400UnlessItIsAPermanentFailure(string kind)
    {
        Assert.Equal(400, HttpApi.StatusFor(Build(kind)));
        Assert.Equal(400, HttpApi.StatusFor(new InvalidOperationException("Listing the books failed.", Build(kind))));
        Assert.Equal(500, HttpApi.StatusFor(new AggregateException(new PermanentException(), Build(kind))));
        Assert.Equal(500, HttpApi.StatusFor(new AggregateException(Build(kind), new PermanentException())));
        Assert.Equal(500, HttpApi.StatusFor(new PermanentException("The view holds what the request should have held.", Build(kind))));
        Assert.Equal(500, HttpApi.StatusFor(new AggregateException(new UnverifiedException(), Build(kind))));

        if (kind != "not a revision")
        {
            Assert.Equal(500, HttpApi.StatusFor(Build(kind, new PermanentException())));
        }
    }

    // All three come last, so that an exception with a status of its own keeps it, such as a
    // permanent one that the function for the user wraps in an UnauthorizedException to have it
    // answered with 401.
    [Theory]
    [InlineData("unauthorized", 401)]
    [InlineData("forbidden", 403)]
    [InlineData("too large", 413)]
    [InlineData("wrong media type", 415)]
    [InlineData("malformed", 400)]
    [InlineData("not found", 404)]
    [InlineData("no items", 404)]
    [InlineData("domain rule", 422)]
    [InlineData("conflict", 409)]
    [InlineData("transient", 503)]
    [InlineData("a caller who went away", 499)]
    [InlineData("a deadline that ran out", 503)]
    public void KeepsTheStatusOfEveryOtherCategoryAlsoForAnExceptionThatIsPermanentOrNotARevisionOrAnEmptyRangeAsWell(string kind, int status)
    {
        foreach (var exception in Together(kind, inner => inner is null ? new PermanentException() : new PermanentException("The note could not be read.", inner)))
        {
            Assert.Equal(status, HttpApi.StatusFor(exception));
        }

        foreach (var exception in Together(kind, _ => new NotARevisionException("abc"), canFixedWrap: false))
        {
            Assert.Equal(status, HttpApi.StatusFor(exception));
        }

        foreach (var exception in Together(kind, inner => Build("an empty range", inner)))
        {
            Assert.Equal(status, HttpApi.StatusFor(exception));
        }
    }

    // An exception may hold another one at any depth, as the inner exception of an inner exception,
    // or inside an aggregate within an aggregate, and the row decides there as well.
    [Fact]
    public void SearchesTheWholeTreeOfAnException()
    {
        var deep = new InvalidOperationException("Handling the request failed.", new InvalidOperationException("Finding the user failed.", new UnauthorizedException()));
        var nested = new AggregateException(new InvalidOperationException("Who knows."), new AggregateException(new PermanentException(), new ConflictException()));

        Assert.Equal(401, HttpApi.StatusFor(deep));
        Assert.Equal(409, HttpApi.StatusFor(nested));
    }

    // A permanent failure that the kit makes around a failure of code that is not its own, such as
    // the constructor of an event, an upcaster, or the client, says what that failure means, so
    // nothing it holds decides the status, as Go keeps such a failure as its text only. A stored
    // event that its type refuses today is a mistake of the server, not a refusal of the request.
    [Theory]
    [InlineData("reading the data of an event for a state")]
    [InlineData("writing the data of an event for a state")]
    [InlineData("upcasting an event")]
    [InlineData("reading the data of an envelope")]
    [InlineData("writing the data of a decided event")]
    [InlineData("a failure of the database that holds a timeout")]
    public void AnswersAPermanentFailureThatTheKitMadeAroundAFailureOfOtherCodeWith500(string site)
    {
        var failure = site switch
        {
            "reading the data of an event for a state" =>
                Assert.Throws<PermanentException>(() => new State<int>(0).Evolve<Signed>((count, _) => count + 1).Replay(new Unsigned(""))),
            "writing the data of an event for a state" =>
                Assert.Throws<PermanentException>(() => new State<int>(0).Evolve<Lent>((count, _) => count + 1).Replay(new Lent(0))),
            "upcasting an event" =>
                Assert.Throws<PermanentException>(() => new Upcasters().Upcast(Signed.EventType, _ => throw new NotFoundException()).Apply(new UpcastEvent(Signed.EventType, new JsonObject()))),
            "reading the data of an envelope" =>
                Assert.Throws<PermanentException>(() => Envelope.Decode<Signed>(Stored.Event("/books/1", "0", Signed.EventType, new JsonObject { ["reader"] = "" }))),
            "writing the data of a decided event" =>
                Assert.Throws<PermanentException>(() => DecidedEvents.Encode("/books/1", Lent.EventType, new Lent(0))),
            "a failure of the database that holds a timeout" =>
                DatabaseFailures.Classify(new TimeoutException("The answer stalled.", new DbApiException(HttpStatusCode.Unauthorized, "unauthorized")), "reading the subject '/books'"),
            _ => throw new ArgumentException($"The site '{site}' is unknown.", nameof(site)),
        };

        Assert.IsType<PermanentException>(failure);
        Assert.NotNull(failure.InnerException);
        Assert.Equal(500, HttpApi.StatusFor(failure));
        Assert.Equal(500, HttpApi.StatusFor(new InvalidOperationException("Handling the request failed.", failure)));
    }

    public static TheoryData<string, string, int> FailuresOfTheDatabase => new()
    {
        { "a bad request", "write", 500 },
        { "a rejected API token", "write", 500 },
        { "a request that is too large", "write", 500 },
        { "a failed precondition", "write", 409 },
        { "a schema violation", "write", 500 },
        { "too many requests", "write", 503 },
        { "an internal error, which leaves the outcome of a write unknown", "write", 500 },
        { "an internal error when reading", "read", 503 },
        { "an unavailable database", "write", 503 },
        { "a database without a valid license", "write", 503 },
        { "a range that cannot be satisfied when reading", "read", 500 },
    };

    // The kit keeps the failure of the client as an inner exception of the category, so that an
    // application reaches the answer of the database. The category decides all the same, so the
    // status is the one of the category.
    [Theory]
    [MemberData(nameof(FailuresOfTheDatabase))]
    public async Task MapsAFailureOfTheDatabaseByItsCategoryAlthoughItWrapsTheFailureOfTheClient(string failure, string call, int status)
    {
        var answer = failure switch
        {
            "a bad request" => FakeDatabase.Status(HttpStatusCode.BadRequest, "bad request"),
            "a rejected API token" => FakeDatabase.Status(HttpStatusCode.Unauthorized, "unauthorized"),
            "a request that is too large" => FakeDatabase.Status(HttpStatusCode.RequestEntityTooLarge, "too large"),
            "a failed precondition" => FakeDatabase.Error(ErrorCodes.PreconditionViolated, "precondition failed"),
            "a schema violation" => FakeDatabase.Error(ErrorCodes.EventSchemaViolated, "event does not match"),
            "too many requests" => FakeDatabase.Status(HttpStatusCode.TooManyRequests, "slow down"),
            "an internal error, which leaves the outcome of a write unknown" => FakeDatabase.Status(HttpStatusCode.InternalServerError, "failed"),
            "an internal error when reading" => FakeDatabase.Status(HttpStatusCode.InternalServerError, "failed"),
            "an unavailable database" => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "shutting down"),
            "a database without a valid license" => FakeDatabase.Error(ErrorCodes.LicenseInvalid, "the license is invalid"),
            "a range that cannot be satisfied when reading" => FakeDatabase.Error(ErrorCodes.RangeUnsatisfiable, "beyond the upper bound"),
            _ => throw new ArgumentException($"The failure '{failure}' is unknown.", nameof(failure)),
        };
        var store = new Store(new FakeDatabase(_ => answer).CreateClient(), Source);

        var exception = call == "write" ? await FailWritingAsync(store) : await FailReadingAsync(store);

        Assert.Equal(status, HttpApi.StatusFor(exception));
        Assert.NotNull(InnerOfType<DbApiException>(exception));
    }

    // A proxy that answers on its own may do so after the database has stored the events, so the
    // outcome of a write is unknown, while reading writes nothing.
    [Fact]
    public async Task MapsAnAnswerThatDoesNotComeFromAnEventSourcingDbByWhatWasDone()
    {
        var store = new Store(new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.BadGateway, "proxy", isFromEventSourcingDb: false)).CreateClient(), Source);

        var writing = await FailWritingAsync(store);
        var reading = await FailReadingAsync(store);

        Assert.Equal(500, HttpApi.StatusFor(writing));
        Assert.IsType<OutcomeUnknownException>(writing);
        Assert.NotNull(writing.InnerException);
        Assert.Equal(503, HttpApi.StatusFor(reading));
        Assert.NotNull(reading.InnerException);
    }

    // The forms in which an exception of the given kind may come with a fixed one: next to it, as
    // one of several, in either order, and around it or inside it, as an inner exception.
    private static IEnumerable<Exception> Together(string kind, Func<Exception?, Exception> fixedOne, bool canFixedWrap = true)
    {
        yield return new AggregateException(Build(kind), fixedOne(null));
        yield return new AggregateException(fixedOne(null), Build(kind));

        if (kind != "not a revision")
        {
            yield return Build(kind, fixedOne(null));
        }

        if (canFixedWrap)
        {
            yield return fixedOne(Build(kind));
        }
    }

    // A NotARevisionException wraps nothing, since only the kit builds it, from a value alone.
    private static Exception Build(string kind, Exception? inner = null) => kind switch
    {
        "unauthorized" => inner is null ? new UnauthorizedException() : new UnauthorizedException("The token expired.", inner),
        "forbidden" => inner is null ? new ForbiddenException() : new ForbiddenException("Only librarians acquire books.", inner),
        "too large" => inner is null ? new RequestTooLargeException() : new RequestTooLargeException("At most 1 byte is read.", inner),
        "wrong media type" => inner is null ? new UnsupportedMediaTypeException() : new UnsupportedMediaTypeException("The body is text/plain.", inner),
        "malformed" => inner is null ? new MalformedRequestException() : new MalformedRequestException("The ID must not be empty.", inner),
        "not found" => inner is null ? new NotFoundException() : new NotFoundException("The book 42 is unknown.", inner),
        "no items" => inner is null ? new NoItemsException() : new NoItemsException("There are no books.", inner),
        "domain rule" => inner is null ? new DomainException("The book is already borrowed.") : new DomainException("The book is already borrowed.", inner),
        "conflict" => inner is null ? new ConflictException() : new ConflictException("The note has changed.", inner),
        "transient" => inner is null ? new TransientException() : new TransientException("The database is shutting down.", inner),
        "a caller who went away" => inner is null ? new OperationCanceledException() : new OperationCanceledException("Reading was canceled.", inner),
        "a deadline that ran out" => inner is null ? new TimeoutException() : new TimeoutException("Reading timed out.", inner),
        "permanent" => inner is null ? new PermanentException() : new PermanentException("The note could not be read.", inner),
        "an outcome that is unknown" => inner is null ? new OutcomeUnknownException() : new OutcomeUnknownException("The outcome of writing '/notes/1' is unknown.", inner),
        "not a revision" when inner is null => new NotARevisionException("abc"),
        "an empty range" => inner is null ? new EmptyRangeException() : new EmptyRangeException("No event lies between 5 and 3.", inner),
        _ => throw new ArgumentException($"The kind '{kind}' is unknown.", nameof(kind)),
    };

    private static async Task<Exception> FailWritingAsync(Store store)
    {
        return await Assert.ThrowsAnyAsync<Exception>(() =>
            store.WriteAsync([new EventOn("/notes/1", new NoteTaken("Hello"))], [Precondition.Unconditionally()], TestContext.Current.CancellationToken));
    }

    private static async Task<Exception> FailReadingAsync(Store store)
    {
        return await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (var _ in store.ReadAsync(Subjects.Exact("/notes/1"), cancellationToken: TestContext.Current.CancellationToken))
            {
            }
        });
    }

    private static TException? InnerOfType<TException>(Exception exception) where TException : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException found)
            {
                return found;
            }
        }

        return null;
    }

    public sealed record NoteTaken(string Text) : IEvent<NoteTaken>
    {
        public static string EventType => "io.architecturekit.test.status-for.note-taken";
    }

    // Refuses a reader that is empty, as a value object does, so that data stored before the rule
    // existed cannot be read anymore.
    public sealed record Signed : IEvent<Signed>
    {
        public Signed(string reader)
        {
            if (reader.Length == 0)
            {
                throw new DomainException("A reader must be named.");
            }

            Reader = reader;
        }

        public static string EventType => "io.architecturekit.test.status-for.signed";

        public string Reader { get; }
    }

    // Has the event type of Signed, but not its rule, as the data stored before the rule existed.
    public sealed record Unsigned(string Reader) : IEvent<Unsigned>
    {
        public static string EventType => Signed.EventType;
    }

    // Fails while its reader is read for a count of zero, as a property that checks a rule may.
    public sealed record Lent(int Count) : IEvent<Lent>
    {
        public static string EventType => "io.architecturekit.test.status-for.lent";

        public string Reader => Count == 0 ? throw new DomainException("A book must be lent at least once.") : "someone";
    }
}
