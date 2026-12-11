using System;
using System.Collections.Frozen;
using System.Globalization;
using System.Net;
using System.Threading;
using EventSourcingDb;
using ClientOutcomeUnknownException = EventSourcingDb.OutcomeUnknownException;

namespace ArchitectureKit;

// Sorts a failure that the client reports into a category, by what the answer of the database
// means. Every message names what failed, given as a phrase such as "reading the subject
// '/books/42'", and every exception keeps the failure of the client as its inner exception, so
// that the status, the code, and the description of the database stay reachable. It is the
// category, though, that tells what the failure means.
//
// The failure of the client is never a cancellation of the caller here, even if it is an
// OperationCanceledException, such as the TaskCanceledException of an HttpClient that timed out.
// Whether the caller canceled is told by the token of the caller alone (see ClassifyRead), so a
// category never derives from OperationCanceledException.
internal static class DatabaseFailures
{
    // The client reports an answer that does not come from an EventSourcingDB with this exception
    // and message, and offers no type of its own for it, so it is told apart by both. A test
    // against an answer of a proxy keeps this in line with the client (see StoreTests).
    private const string NotEventSourcingDbMessage = "Server must be EventSourcingDB.";

    // The codes with which the database refuses a request for now: it is shutting down, its store
    // refuses to be written for the time being, or it waits for somebody to do something, such as
    // to free space on the disk, to restart it after its store failed, or to give it a license
    // that covers more. Trying the same request again later may succeed. A store that has reached
    // the capacity of its license belongs with them: trying again after reading the state anew,
    // as for a conflict, would never help.
    private static readonly FrozenSet<string> TransientCodes = FrozenSet.Create(
        StringComparer.Ordinal,
        ErrorCodes.ServerShuttingDown,
        ErrorCodes.StoreReadOnly,
        ErrorCodes.IndexesRebuilding,
        ErrorCodes.RestoreInProgress,
        ErrorCodes.DiskFull,
        ErrorCodes.StoreFailed,
        ErrorCodes.LicenseInvalid,
        ErrorCodes.CapacityExceeded);

    // Sorts a failure by what the answer of the database means. The rules apply to writing, and to
    // reading as well, apart from a 409 without a code, which ClassifyRead sorts before.
    //
    // An error the database reports with a code is sorted by its code alone, since a database that
    // offers the v2 API reports the errors of a request with the status 200, and the client gives
    // the errors of the v1 API the code of the v2 API wherever it clearly matches one. A code the
    // kit does not know, from a database newer than the client, is permanent: the database
    // reports an error with a code only when it refused the request.
    //
    // A failure without a code is sorted by its status. Without an answer, the database is
    // unreachable or the connection broke, which is transient. An error within a stream, which a
    // database that offers just the v1 API reports with the status 200 and without a code, is
    // transient, as are 408, 429, and every status of 500 and above. A 409 means that a
    // precondition did not hold, or, if its description starts with "schema conflict", that an
    // event does not match its schema. Every other status means that the request itself is wrong.
    public static Exception Classify(Exception failure, string doing)
    {
        if (Find<IncompatibleServerException>(failure) is not null)
        {
            return new PermanentException(Failed(doing, "the database does not support what the request needs, and has to be upgraded"), failure) { HasForeignCause = true };
        }

        var answer = Find<DbApiException>(failure);
        if (!string.IsNullOrEmpty(answer?.Code))
        {
            if (answer.Code == ErrorCodes.PreconditionViolated)
            {
                return new ConflictException(Failed(doing), failure);
            }

            return TransientCodes.Contains(answer.Code)
                ? new TransientException(Failed(doing), failure)
                : new PermanentException(Failed(doing), failure) { HasForeignCause = true };
        }

        if (answer is null)
        {
            return IsNotFromEventSourcingDb(failure)
                ? new TransientException(Failed(doing, "the answer does not come from an EventSourcingDB"), failure)
                : new TransientException(Failed(doing), failure);
        }

        return answer.Status switch
        {
            HttpStatusCode.OK or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError =>
                new TransientException(Failed(doing), failure),
            HttpStatusCode.Conflict when answer.Description.StartsWith("schema conflict", StringComparison.Ordinal) =>
                new PermanentException(Failed(doing), failure) { HasForeignCause = true },
            HttpStatusCode.Conflict =>
                new ConflictException(Failed(doing), failure),
            HttpStatusCode.Unauthorized =>
                new PermanentException(Failed(doing, "the database rejected the API token"), failure) { HasForeignCause = true },
            _ =>
                new PermanentException(Failed(doing), failure) { HasForeignCause = true },
        };
    }

    // Sorts the failure of a read. A read that the caller canceled has seen only some of the
    // events, and whatever the client reports then is a consequence of that, so it is reported as
    // a cancellation, never as a failure that could pass for a complete read.
    //
    // Reading has no preconditions, so a 409 without a code, which only a database that offers
    // just the v1 API sends, is a refusal of the request like any other, which is permanent.
    public static Exception ClassifyRead(Exception failure, string doing, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Canceled(doing, cancellationToken, failure);
        }

        if (Find<DbApiException>(failure) is { Code: null or "", Status: HttpStatusCode.Conflict })
        {
            return new PermanentException(Failed(doing), failure) { HasForeignCause = true };
        }

        return Classify(failure, doing);
    }

    // Sorts the failure of a write. The client decides whether a write may have been stored
    // nonetheless, by the same rule in every SDK of EventSourcingDB, and reports that with its
    // OutcomeUnknownException. A write that was certainly not stored keeps the category that
    // Classify sorts it into, so that trying it again unchanged cannot store its events twice.
    public static Exception ClassifyWrite(Exception failure, string doing)
    {
        if (Find<ClientOutcomeUnknownException>(failure) is null)
        {
            return Classify(failure, doing);
        }

        return IsNotFromEventSourcingDb(failure)
            ? new OutcomeUnknownException($"The outcome of {doing} is unknown, since the answer does not come from an EventSourcingDB, and its events may have been stored.", failure)
            : new OutcomeUnknownException($"The outcome of {doing} is unknown, since its events may have been stored.", failure);
    }

    // Tells whether the database refused to register a schema because the event type has one
    // already, or because stored events of the type do not match it, which only the schemas
    // registered afterwards tell apart (see Store.RegisterSchemasAsync). A database that offers
    // just the v1 API answers both with 409, which the client gives the matching code, and any
    // other 409 of it is taken for one of them, too.
    public static bool IsSchemaConflict(Exception refusal)
    {
        return Find<DbApiException>(refusal) switch
        {
            { Code: ErrorCodes.EventSchemaAlreadyRegistered or ErrorCodes.EventSchemaViolated } => true,
            { Code: null or "", Status: HttpStatusCode.Conflict } => true,
            _ => false,
        };
    }

    // Reports that the database refused the schema of an event type, for example because stored
    // events of the type do not match it, which is permanent, whatever the reason.
    public static PermanentException SchemaRefused(string eventType, Exception refusal)
    {
        return new PermanentException($"The database refused the schema of the event type {Quoted.Of(eventType)}.", refusal) { HasForeignCause = true };
    }

    // Reports that an observation ended, which the database never does on its own, so trying again
    // may succeed.
    public static TransientException StreamEnded(string doing) =>
        new(Failed(doing, "the stream of events ended"));

    // Reports that the caller canceled what the phrase names, with the token of the caller, as
    // .NET expects of a cancellation.
    public static OperationCanceledException Canceled(string doing, CancellationToken cancellationToken, Exception? innerException = null)
    {
        return new OperationCanceledException($"{Capitalized(doing)} was canceled.", innerException, cancellationToken);
    }

    private static string Failed(string doing) => $"{Capitalized(doing)} failed.";

    private static string Failed(string doing, string reason) => $"{Capitalized(doing)} failed, since {reason}.";

    private static string Capitalized(string doing) => string.Concat(doing[..1].ToUpper(CultureInfo.InvariantCulture), doing[1..]);

    private static bool IsNotFromEventSourcingDb(Exception failure) =>
        Find<InvalidOperationException>(failure) is { Message: NotEventSourcingDbMessage };

    // Finds an exception of the given type in the failure or in its inner exceptions, as the client
    // may wrap the failure, for example in its OutcomeUnknownException, and as a category wraps the
    // failure of the client.
    internal static TException? Find<TException>(Exception failure) where TException : Exception
    {
        for (Exception? current = failure; current is not null; current = current.InnerException)
        {
            if (current is TException found)
            {
                return found;
            }
        }

        return null;
    }
}
