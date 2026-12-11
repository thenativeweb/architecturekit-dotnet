using System;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// The statuses that failures are answered with, as one table, so that StatusFor and every answer
// of the kit agree. The first row that matches anywhere in an exception wins, so the order is part
// of the mapping.
internal static class StatusTable
{
    private static readonly Row[] Rows =
    [
        new(exception => exception is UnauthorizedException, StatusCodes.Status401Unauthorized),
        new(exception => exception is ForbiddenException, StatusCodes.Status403Forbidden),
        new(exception => exception is RequestTooLargeException, StatusCodes.Status413PayloadTooLarge),
        new(exception => exception is UnsupportedMediaTypeException, StatusCodes.Status415UnsupportedMediaType),
        new(exception => exception is MalformedRequestException, StatusCodes.Status400BadRequest),
        new(exception => exception is NotFoundException or NoItemsException, StatusCodes.Status404NotFound),
        new(exception => exception is DomainException, StatusCodes.Status422UnprocessableEntity),

        // An unknown outcome and a view that did not catch up come before a conflict, a transient
        // failure, and the end of the request, since trying again may store the events twice.
        new(exception => exception is OutcomeUnknownException, StatusCodes.Status500InternalServerError),
        new(exception => exception is NotCaughtUpException, StatusCodes.Status500InternalServerError),

        // A conflict is transient as well, and 409 says more than 503.
        new(exception => exception is ConflictException, StatusCodes.Status409Conflict),
        new(exception => exception is TransientException, StatusCodes.Status503ServiceUnavailable),

        // A deadline comes before a cancellation, since HttpClient reports its timeout as a
        // TaskCanceledException that wraps a TimeoutException.
        new(exception => exception is TimeoutException, StatusCodes.Status503ServiceUnavailable),
        new(exception => exception is OperationCanceledException, StatusCodes.Status499ClientClosedRequest),

        // A permanent failure is the mistake of the server, even if it says that a value is not a
        // revision, or that a range is empty, so it comes before both.
        new(exception => exception is PermanentException, StatusCodes.Status500InternalServerError),
        new(exception => exception is NotARevisionException or EmptyRangeException, StatusCodes.Status400BadRequest),
    ];

    // Returns the status, and the exception that decided it, whose text a caller may be told. A
    // cancellation means that the caller went away only if it did: anything else that gave up on
    // its behalf, such as a timeout of the application, is a failure of the server.
    //
    // The search ends at a permanent failure that the kit made around a failure of code that is
    // not its own, since the kit has decided what that failure means (see
    // PermanentException.HasForeignCause). Only the status is decided like this, while Find, which
    // looks for what an exception carries, still searches everything.
    public static (int Status, Exception Deciding) Decide(Exception exception, bool hasCallerGoneAway)
    {
        foreach (var row in Rows)
        {
            if (Search(exception, row.Matches, isLeaf: candidate => candidate is PermanentException { HasForeignCause: true }) is { } deciding)
            {
                var isFailureOfTheServer = row.Status == StatusCodes.Status499ClientClosedRequest && !hasCallerGoneAway;

                return (isFailureOfTheServer ? StatusCodes.Status503ServiceUnavailable : row.Status, deciding);
            }
        }

        return (StatusCodes.Status500InternalServerError, exception);
    }

    public static Exception? Find(Exception exception, Func<Exception, bool> matches) =>
        Search(exception, matches, isLeaf: _ => false);

    // Searches the exception and everything it holds, depth first and in order, as errors.Is does
    // in Go, apart from what a leaf holds. An aggregate holds its inner exceptions, the first of
    // which is its InnerException as well, so only they are searched.
    private static Exception? Search(Exception exception, Func<Exception, bool> matches, Func<Exception, bool> isLeaf)
    {
        if (matches(exception))
        {
            return exception;
        }

        if (isLeaf(exception))
        {
            return null;
        }

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                if (Search(inner, matches, isLeaf) is { } found)
                {
                    return found;
                }
            }

            return null;
        }

        return exception.InnerException is { } innerException ? Search(innerException, matches, isLeaf) : null;
    }

    private sealed record Row(Func<Exception, bool> Matches, int Status);
}
