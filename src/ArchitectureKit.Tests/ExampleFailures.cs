using System;
using ArchitectureKit.AspNetCore;

namespace ArchitectureKit.Tests;

// One failure of every kind that the status table knows, and one that it does not, by name, as the
// tests of handling a command throw them from turning a request into a command. A new exception per
// call, so that a test can tell it apart from every other one.
public static class ExampleFailures
{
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
