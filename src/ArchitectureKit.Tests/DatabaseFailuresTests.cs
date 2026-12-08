using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using Xunit;
using ClientOutcomeUnknownException = EventSourcingDb.OutcomeUnknownException;

namespace ArchitectureKit.Tests;

// The rules by which a failure the client reports is sorted into a category. The tests of the
// store check the same rules against a database that answers as given (see FakeDatabase).
public class DatabaseFailuresTests
{
    private const string Doing = "writing to the subject '/books/42'";

    // A description that names another category, so that a test shows that the text decides
    // nothing.
    private const string MisleadingDescription = "precondition-violated: the server is shutting down";

    [Theory]
    [InlineData(HttpStatusCode.OK, typeof(TransientException))]
    [InlineData(HttpStatusCode.BadRequest, typeof(PermanentException))]
    [InlineData(HttpStatusCode.Unauthorized, typeof(PermanentException))]
    [InlineData(HttpStatusCode.RequestTimeout, typeof(TransientException))]
    [InlineData(HttpStatusCode.RequestEntityTooLarge, typeof(PermanentException))]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(TransientException))]
    [InlineData(HttpStatusCode.InternalServerError, typeof(TransientException))]
    [InlineData(HttpStatusCode.BadGateway, typeof(TransientException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(TransientException))]
    public void SortsAnAnswerWithoutACodeByItsStatusNotByItsText(HttpStatusCode status, Type category)
    {
        var failure = DatabaseFailures.Classify(new DbApiException(status, MisleadingDescription), Doing);

        Assert.IsType(category, failure);
    }

    [Theory]
    [InlineData(ErrorCodes.PreconditionViolated, typeof(ConflictException))]
    [InlineData(ErrorCodes.ServerShuttingDown, typeof(TransientException))]
    [InlineData(ErrorCodes.StoreReadOnly, typeof(TransientException))]
    [InlineData(ErrorCodes.IndexesRebuilding, typeof(TransientException))]
    [InlineData(ErrorCodes.RestoreInProgress, typeof(TransientException))]
    [InlineData(ErrorCodes.DiskFull, typeof(TransientException))]
    [InlineData(ErrorCodes.StoreFailed, typeof(TransientException))]
    [InlineData(ErrorCodes.LicenseInvalid, typeof(TransientException))]
    [InlineData(ErrorCodes.CapacityExceeded, typeof(TransientException))]
    [InlineData(ErrorCodes.SubjectMalformed, typeof(PermanentException))]
    [InlineData(ErrorCodes.EventSchemaViolated, typeof(PermanentException))]
    [InlineData(ErrorCodes.RangeUnsatisfiable, typeof(PermanentException))]
    [InlineData(ErrorCodes.EventTooLarge, typeof(PermanentException))]
    [InlineData(ErrorCodes.DataMalformed, typeof(PermanentException))]
    [InlineData(ErrorCodes.QueryUnevaluable, typeof(PermanentException))]
    [InlineData("https://docs.eventsourcingdb.io/errors/from-a-newer-database", typeof(PermanentException))]
    public void SortsAnErrorWithACodeByItsCodeAlone(string code, Type category)
    {
        var failure = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.OK, MisleadingDescription, code), Doing);

        Assert.IsType(category, failure);
    }

    [Fact]
    public void KeepsAConflictApartFromTheOtherTransientFailures()
    {
        var conflict = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.PreconditionViolated), Doing);
        var transient = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.ServerShuttingDown), Doing);

        Assert.IsType<ConflictException>(conflict);
        Assert.False(transient is ConflictException);
    }

    [Fact]
    public void SortsByTheCodeRatherThanByTheStatusOfTheAnswer()
    {
        var permanent = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.ServiceUnavailable, "", ErrorCodes.SubjectMalformed), Doing);
        var transient = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.BadRequest, "", ErrorCodes.ServerShuttingDown), Doing);

        Assert.IsType<PermanentException>(permanent);
        Assert.IsType<TransientException>(transient);
    }

    // A database that offers just the v1 API answers both with 409, and only the start of the
    // description tells them apart.
    [Fact]
    public void TellsAConflictFromASchemaViolationOnlyByTheStartOfTheDescription()
    {
        var schemaViolation = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.Conflict, "schema conflict: data does not match"), Doing);
        var conflict = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.Conflict, "state conflict, not a schema conflict"), Doing);

        Assert.IsType<PermanentException>(schemaViolation);
        Assert.IsType<ConflictException>(conflict);
    }

    [Fact]
    public void NamesARejectedApiToken()
    {
        var failure = DatabaseFailures.Classify(new DbApiException(HttpStatusCode.Unauthorized, "unauthorized"), Doing);

        Assert.IsType<PermanentException>(failure);
        Assert.Equal("Writing to the subject '/books/42' failed, since the database rejected the API token.", failure.Message);
    }

    // A proxy in front of the database may answer on its own while the database restarts, so such
    // an answer is transient, but named, since it may come from a wrong address as well.
    [Fact]
    public void NamesAnAnswerThatDoesNotComeFromAnEventSourcingDb()
    {
        var notEventSourcingDb = new InvalidOperationException("Server must be EventSourcingDB.");

        var failure = DatabaseFailures.Classify(notEventSourcingDb, Doing);

        Assert.IsType<TransientException>(failure);
        Assert.Equal("Writing to the subject '/books/42' failed, since the answer does not come from an EventSourcingDB.", failure.Message);
        Assert.Same(notEventSourcingDb, failure.InnerException);
    }

    [Fact]
    public void SortsARequestThatTheDatabaseDoesNotSupportAsPermanentAndNamesIt()
    {
        var incompatible = new IncompatibleServerException("The server does not offer the v2 API, which a recursive precondition needs.");

        var failure = DatabaseFailures.Classify(incompatible, Doing);

        Assert.IsType<PermanentException>(failure);
        Assert.Equal("Writing to the subject '/books/42' failed, since the database does not support what the request needs, and has to be upgraded.", failure.Message);
        Assert.Same(incompatible, failure.InnerException);
    }

    // A connection that stalled must not look like the cancellation of the caller, who may catch
    // OperationCanceledException to tell that apart.
    [Fact]
    public void SortsAConnectionThatStalledAsTransientAndKeepsTheStallReachable()
    {
        var stall = new ConnectionStalledException("The connection stalled.");

        var failure = DatabaseFailures.Classify(stall, Doing);

        Assert.IsType<TransientException>(failure);
        Assert.Same(stall, failure.InnerException);
        Assert.False(failure is OperationCanceledException);
    }

    [Fact]
    public void ReadsNoStatusAndNoCodeFromAFailureWithoutAnAnswer()
    {
        var failure = DatabaseFailures.Classify(new HttpRequestException($"409 {ErrorCodes.PreconditionViolated} {ErrorCodes.SubjectMalformed}"), Doing);

        Assert.IsType<TransientException>(failure);
    }

    [Fact]
    public void KeepsTheFailureOfTheClientAndWordsWhatFailed()
    {
        var answer = new DbApiException(HttpStatusCode.OK, "the subject is malformed", ErrorCodes.SubjectMalformed);

        var failure = DatabaseFailures.Classify(answer, Doing);

        Assert.Equal("Writing to the subject '/books/42' failed.", failure.Message);
        Assert.Same(answer, failure.InnerException);
    }

    // An HttpClient that times out throws a TaskCanceledException, which is an
    // OperationCanceledException, although the caller canceled nothing.
    [Fact]
    public void KeepsAFailureOfTheClientThatLooksLikeACancellationButNotAsACancellation()
    {
        var timeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());

        var failure = DatabaseFailures.Classify(timeout, Doing);

        Assert.IsType<TransientException>(failure);
        Assert.Same(timeout, failure.InnerException);
        Assert.False(failure is OperationCanceledException);
    }

    [Theory]
    [InlineData("state conflict")]
    [InlineData("schema conflict")]
    public void SortsA409WithoutACodeAsPermanentWhenReadingWhateverItsDescriptionSinceReadingHasNoPreconditions(string description)
    {
        var failure = DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.Conflict, description), "reading the subject '/books/42'", CancellationToken.None);

        Assert.IsType<PermanentException>(failure);
    }

    // The category of a 409 differs between reading and writing, but the answer of the database
    // stays reachable all the same.
    [Fact]
    public void KeepsTheAnswerOfA409WhenReading()
    {
        var answer = new DbApiException(HttpStatusCode.Conflict, "state conflict: beyond the upper bound");

        var failure = DatabaseFailures.ClassifyRead(answer, "reading the subject '/books/42'", CancellationToken.None);

        Assert.IsType<PermanentException>(failure);
        Assert.Equal("Reading the subject '/books/42' failed.", failure.Message);
        Assert.Same(answer, failure.InnerException);
    }

    [Fact]
    public void SortsAReadFromTheLatestEventBeyondTheUpperBoundAsPermanentByItsCode()
    {
        var failure = DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.RangeUnsatisfiable), "reading the subject '/books/42'", CancellationToken.None);

        Assert.IsType<PermanentException>(failure);
    }

    [Fact]
    public void SortsEveryOtherFailureOfAReadAsAnyOtherFailure()
    {
        const string reading = "reading the subject '/books/42'";

        Assert.IsType<TransientException>(DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.ServiceUnavailable, ""), reading, CancellationToken.None));
        Assert.IsType<TransientException>(DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.IndexesRebuilding), reading, CancellationToken.None));
        Assert.IsType<PermanentException>(DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.BadRequest, ""), reading, CancellationToken.None));
        Assert.IsType<TransientException>(DatabaseFailures.ClassifyRead(new HttpRequestException("Connection refused."), reading, CancellationToken.None));
        Assert.IsType<PermanentException>(DatabaseFailures.ClassifyRead(new IncompatibleServerException("The server is too old."), reading, CancellationToken.None));
        Assert.Equal(
            "Reading the subject '/books/42' failed, since the database rejected the API token.",
            DatabaseFailures.ClassifyRead(new DbApiException(HttpStatusCode.Unauthorized, ""), reading, CancellationToken.None).Message);
    }

    // Whatever the client reports once the caller has canceled is a consequence of that, even an
    // answer of the database.
    [Fact]
    public void ReportsTheCancellationOfTheCallerRatherThanAFailureOfARead()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var answer = new DbApiException(HttpStatusCode.Conflict, "state conflict");

        var failure = DatabaseFailures.ClassifyRead(answer, "reading the subject '/books/42'", cancellation.Token);

        var canceled = Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal("Reading the subject '/books/42' was canceled.", canceled.Message);
        Assert.Same(answer, canceled.InnerException);
    }

    [Fact]
    public void SortsATimeoutOfTheClientAsTransientWhenReadingIfTheCallerCanceledNothing()
    {
        var timeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());

        var failure = DatabaseFailures.ClassifyRead(timeout, "reading the subject '/books/42'", CancellationToken.None);

        Assert.IsType<TransientException>(failure);
    }

    [Fact]
    public void SortsAFailedWriteAsAnyOtherFailureUnlessTheClientReportsAnUnknownOutcome()
    {
        Assert.IsType<ConflictException>(DatabaseFailures.ClassifyWrite(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.PreconditionViolated), Doing));
        Assert.IsType<PermanentException>(DatabaseFailures.ClassifyWrite(new DbApiException(HttpStatusCode.OK, "", ErrorCodes.EventSchemaViolated), Doing));
        Assert.IsType<ConflictException>(DatabaseFailures.ClassifyWrite(new DbApiException(HttpStatusCode.Conflict, "state conflict"), Doing));
        Assert.IsType<PermanentException>(DatabaseFailures.ClassifyWrite(new DbApiException(HttpStatusCode.BadRequest, ""), Doing));
        Assert.IsType<TransientException>(DatabaseFailures.ClassifyWrite(new DbApiException(HttpStatusCode.ServiceUnavailable, ""), Doing));
        Assert.IsType<TransientException>(DatabaseFailures.ClassifyWrite(new HttpRequestException("Connection refused."), Doing));
    }

    // The client refuses such a write before it sends it, so it has certainly stored nothing.
    [Fact]
    public void SortsAWriteThatTheDatabaseDoesNotSupportAsPermanentRatherThanAsAnUnknownOutcome()
    {
        var failure = DatabaseFailures.ClassifyWrite(new IncompatibleServerException("The server is too old."), Doing);

        Assert.IsType<PermanentException>(failure);
    }

    [Fact]
    public void ReportsAWriteThatTheClientReportsAsAnUnknownOutcomeAsOne()
    {
        var cause = new DbApiException(HttpStatusCode.BadGateway, "bad gateway");
        var clientOutcomeUnknown = new ClientOutcomeUnknownException(cause);

        var failure = DatabaseFailures.ClassifyWrite(clientOutcomeUnknown, Doing);

        Assert.IsType<OutcomeUnknownException>(failure);
        Assert.Equal("The outcome of writing to the subject '/books/42' is unknown, since its events may have been stored.", failure.Message);
        Assert.Same(clientOutcomeUnknown, failure.InnerException);
        Assert.Same(cause, failure.InnerException?.InnerException);
    }

    [Fact]
    public void NamesAnUnknownOutcomeThatComesFromAnAnswerThatDoesNotComeFromAnEventSourcingDb()
    {
        var failure = DatabaseFailures.ClassifyWrite(new ClientOutcomeUnknownException(new InvalidOperationException("Server must be EventSourcingDB.")), Doing);

        Assert.IsType<OutcomeUnknownException>(failure);
        Assert.Equal(
            "The outcome of writing to the subject '/books/42' is unknown, since the answer does not come from an EventSourcingDB, and its events may have been stored.",
            failure.Message);
    }

    [Fact]
    public void KeepsTheUnknownOutcomeAndTheStallReachableAfterAWriteThatStalled()
    {
        var stall = new ConnectionStalledException("The connection stalled.");

        var failure = DatabaseFailures.ClassifyWrite(new ClientOutcomeUnknownException(stall), Doing);

        Assert.IsType<OutcomeUnknownException>(failure);
        Assert.IsType<ClientOutcomeUnknownException>(failure.InnerException);
        Assert.Same(stall, failure.InnerException?.InnerException);
        Assert.False(failure is OperationCanceledException);
    }

    // An HttpClient that times out, or a request that was canceled without the caller canceling,
    // throws a TaskCanceledException, which must not turn an unknown outcome into what looks like
    // the cancellation of the caller.
    [Fact]
    public void KeepsAnUnknownOutcomeThatTheClientReportsForWhatLooksLikeACancellationAsAnUnknownOutcome()
    {
        Exception[] causes =
        [
            new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException()),
            new TaskCanceledException("A task was canceled."),
        ];

        foreach (var cause in causes)
        {
            var clientOutcomeUnknown = new ClientOutcomeUnknownException(cause);

            var failure = DatabaseFailures.ClassifyWrite(clientOutcomeUnknown, Doing);

            Assert.IsType<OutcomeUnknownException>(failure);
            Assert.Equal("The outcome of writing to the subject '/books/42' is unknown, since its events may have been stored.", failure.Message);
            Assert.Same(clientOutcomeUnknown, failure.InnerException);
            Assert.Same(cause, failure.InnerException?.InnerException);
            Assert.False(failure is OperationCanceledException);
        }
    }

    // Whether the database refused to register a schema because the event type has one already, or
    // because stored events of the type do not match it, which only the schemas registered
    // afterwards tell apart. A database that offers just the v1 API answers both with 409.
    [Theory]
    [InlineData(ErrorCodes.EventSchemaAlreadyRegistered, HttpStatusCode.OK, true)]
    [InlineData(ErrorCodes.EventSchemaViolated, HttpStatusCode.OK, true)]
    [InlineData(ErrorCodes.EventSchemaMalformed, HttpStatusCode.OK, false)]
    [InlineData(ErrorCodes.ServerShuttingDown, HttpStatusCode.OK, false)]
    [InlineData(ErrorCodes.EventSchemaMalformed, HttpStatusCode.Conflict, false)]
    [InlineData(null, HttpStatusCode.Conflict, true)]
    [InlineData(null, HttpStatusCode.BadRequest, false)]
    [InlineData(null, HttpStatusCode.InternalServerError, false)]
    public void TellsWhichRefusalOfARegistrationIsASchemaConflict(string? code, HttpStatusCode status, bool isSchemaConflict)
    {
        Assert.Equal(isSchemaConflict, DatabaseFailures.IsSchemaConflict(new DbApiException(status, "refused", code)));
    }

    [Fact]
    public void TakesAFailureWithoutAnAnswerForNoSchemaConflict()
    {
        Assert.False(DatabaseFailures.IsSchemaConflict(new HttpRequestException("Connection refused.")));
    }
}
