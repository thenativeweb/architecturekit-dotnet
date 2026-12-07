using System;
using ArchitectureKit.AspNetCore;
using Xunit;

namespace ArchitectureKit.Tests;

// One failure of every kind that the status table knows, and one that it does not, by name, as the
// tests of commands and queries throw them from turning a request into a command or a query. A new
// exception per call, so that a test can tell it apart from every other one.
public static class ExampleFailures
{
    // Every failure of Of, with the status that the status table gives it.
    public static TheoryData<string, int> WithTheirStatus => new()
    {
        { "without a status", 500 },
        { "malformed", 400 },
        { "unauthorized", 401 },
        { "forbidden", 403 },
        { "not found", 404 },
        { "no items", 404 },
        { "not found with no items", 404 },
        { "too large", 413 },
        { "no JSON", 415 },
        { "domain", 422 },
        { "not a revision", 400 },
        { "permanent with not a revision", 500 },
        { "conflict", 409 },
        { "transient", 503 },
        { "permanent", 500 },
        { "unverified", 500 },
        { "outcome unknown", 500 },
        { "not caught up", 500 },
        { "canceled", 499 },
        { "timed out", 503 },
    };

    public static Exception Of(string failure) => failure switch
    {
        "without a status" => new InvalidOperationException("The ID must not be empty."),
        "malformed" => new MalformedRequestException("The ID must not be empty."),
        "unauthorized" => new UnauthorizedException("No user is given."),
        "forbidden" => new ForbiddenException("Only members may borrow books."),
        "not found" => new NotFoundException("The book 42 is unknown."),
        "no items" => new NoItemsException("The query found no items."),
        "not found with no items" => new NotFoundException("The book 42 is unknown.", new NoItemsException("The query found no items.")),
        "too large" => new RequestTooLargeException("The request body is too large, since at most 10 bytes are read."),
        "no JSON" => new UnsupportedMediaTypeException("The request body must be JSON."),
        "domain" => new DomainException("The reader is suspended."),
        "not a revision" => new NotARevisionException("abc"),
        "permanent with not a revision" => new PermanentException("The stored revision is broken.", new NotARevisionException("abc")),
        "conflict" => new ConflictException("The subject '/books/42' has changed."),
        "transient" => new TransientException("redis://10.0.3.9 is down."),
        "permanent" => new PermanentException("The schema does not fit."),
        "unverified" => new UnverifiedException("The signature does not fit."),
        "outcome unknown" => new OutcomeUnknownException("The ID service did not answer."),
        "not caught up" => NotCaughtUpException.TimedOut(TimeSpan.FromMilliseconds(20)),
        "canceled" => new OperationCanceledException("The lookup was canceled."),
        "timed out" => new TimeoutException("The lookup timed out."),
        _ => throw new ArgumentOutOfRangeException(nameof(failure), failure, "The failure is unknown."),
    };
}
