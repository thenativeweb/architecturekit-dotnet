using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ArchitectureKit.Tests;

public class HandleTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<Book> BookState =
        new State<Book>(new Book(null))
            .Evolve<BookBorrowed>((book, borrowed) => book with { Reader = borrowed.Reader });

    private static readonly Decider<BorrowBook, Book> BorrowBookDecider =
        Decider.For(BookState, (BorrowBook command, Book book) =>
            book.Reader is null
                ? [new BookBorrowed(command.Reader)]
                : throw new DomainException($"The book is already borrowed by {book.Reader}."));

    public sealed record Book(string? Reader);

    public sealed record BorrowRequest(string Reader);

    // The preconditions have no field of their own, so that two commands with the same subject and
    // reader are equal.
    public sealed record BorrowBook(string Subject, string Reader) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.http.book-borrowed";
    }

    private static readonly SubjectScheme BookScheme = new("/books/{id}");

    private static readonly Decider<ShelveBook, Book> ShelveBookDecider =
        Decider.For(BookState, (ShelveBook _, Book _) => [new BookBorrowed("nobody")]);

    public sealed record ShelveRequest(string Id);

    // Its subject is built from an ID that nobody checked, which is a mistake of the application.
    public sealed record ShelveBook(string Id) : ICommand
    {
        public string Subject => BookScheme.Build(Id);

        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    // A view that never catches up, as one whose projection stopped.
    private sealed class NeverCatchingUpView : IRevisioned
    {
        public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);

        public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);
    }

    [Fact]
    public async Task ExecutesTheCommandThatTheRequestIsTurnedInto()
    {
        var subject = UniqueNames.Subject("handle");
        var exchange = Borrowing("""{"reader":"jane"}""");

        var handled = await HttpApi.HandleAsync(
            exchange.HttpContext,
            (HttpContext _, BorrowRequest request, NoUser _) => new BorrowBook(subject, request.Reader),
            BorrowBookDecider);

        Assert.Equal(new BorrowBook(subject, "jane"), handled.Command);
        var written = Assert.Single(handled.Events);
        Assert.Equal(BookBorrowed.EventType, written.Type);
        Assert.Equal(subject, written.Subject);
    }

    // Turning a request into a command may need to ask something, such as a service that makes up
    // IDs, so it may take its time, and ends with the request.
    [Fact]
    public async Task TurnsTheRequestIntoACommandAsynchronously()
    {
        var subject = UniqueNames.Subject("handle");
        var exchange = Borrowing("""{"reader":"jane"}""");
        CancellationToken? received = null;

        var handled = await HttpApi.HandleAsync(
            exchange.HttpContext,
            async (HttpContext _, BorrowRequest request, NoUser _, CancellationToken cancellationToken) =>
            {
                received = cancellationToken;
                await Task.Yield();

                return new BorrowBook(subject, request.Reader);
            },
            BorrowBookDecider);

        Assert.Equal(new BorrowBook(subject, "jane"), handled.Command);
        Assert.Equal(exchange.HttpContext.RequestAborted, received);
    }

    // A failure after the request was turned into a command carries the command, so that a handler
    // can answer with something that the command holds.
    [Fact]
    public async Task FailsWithTheCommandWhenExecutingItFails()
    {
        var subject = UniqueNames.Subject("handle");
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (_, request, _) => new BorrowBook(subject, request.Reader);

        await HttpApi.HandleAsync(Borrowing("""{"reader":"jane"}""").HttpContext, toCommand, BorrowBookDecider);

        var exception = await Assert.ThrowsAsync<DomainException>(() =>
            HttpApi.HandleAsync(Borrowing("""{"reader":"john"}""").HttpContext, toCommand, BorrowBookDecider));

        Assert.Equal("The book is already borrowed by jane.", exception.Message);
        Assert.True(Handled.TryGetCommand<BorrowBook>(exception, out var command));
        Assert.Equal(new BorrowBook(subject, "john"), command);
    }

    // The user comes first, so that a caller who is not allowed in learns nothing about the body.
    [Fact]
    public async Task DeterminesTheUserBeforeTheBody()
    {
        var exchange = new Exchange(configureServices: services =>
            {
                services.AddHttpApi<string>((_, _) => throw new UnauthorizedException("The token has expired."));
                services.AddSingleton(new Store(database.Client, Source));
            })
            .WithBody("text/plain", "not even JSON");

        var exception = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            HttpApi.HandleAsync(
                exchange.HttpContext,
                (HttpContext _, BorrowRequest request, string user) => throw new InvalidOperationException("The request must not be turned into a command."),
                BorrowBookDecider));

        Assert.Equal("The token has expired.", exception.Message);
        Assert.False(Handled.TryGetCommand<BorrowBook>(exception, out _));
    }

    [Fact]
    public async Task ReadsTheBodyBeforeTurningTheRequestIntoACommand()
    {
        var exchange = Borrowing("""{"reader":42}""");

        var exception = await Assert.ThrowsAsync<MalformedRequestException>(() =>
            HttpApi.HandleAsync(
                exchange.HttpContext,
                (HttpContext _, BorrowRequest request, NoUser _) => throw new InvalidOperationException("The request must not be turned into a command."),
                BorrowBookDecider));

        Assert.Equal("The field 'reader' must be a string.", exception.Message);
    }

    // A failure of turning the request into a command comes back as it is, and without a command.
    [Fact]
    public async Task FailsAsTurningTheRequestIntoACommandFails()
    {
        var exchange = Borrowing("""{"reader":"jane"}""");
        var failure = new ForbiddenException("Only members may borrow books.");

        var exception = await Assert.ThrowsAsync<ForbiddenException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest _, NoUser _) => throw failure, BorrowBookDecider));

        Assert.Same(failure, exception);
        Assert.False(Handled.TryGetCommand<BorrowBook>(exception, out _));
    }

    // Without a store, the request is turned into a command, but the command cannot run.
    [Fact]
    public async Task FailsWithTheCommandWithoutAStore()
    {
        var subject = UniqueNames.Subject("handle");
        var exchange = new Exchange(configureServices: services => services.AddPublicHttpApi())
            .WithBody("application/json", """{"reader":"jane"}""");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest request, NoUser _) => new BorrowBook(subject, request.Reader), BorrowBookDecider));

        Assert.Equal("The HTTP API has no store to execute the command with; register one with AddArchitectureKit.", exception.Message);
        Assert.True(Handled.TryGetCommand<BorrowBook>(exception, out var command));
        Assert.Equal(new BorrowBook(subject, "jane"), command);
    }

    public static TheoryData<string, int> FailuresOfTurningTheRequestIntoACommand => new()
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

    // The failure comes back as it is, rather than wrapped, so that a catch of the application
    // matches it, and its status is the one of its kind.
    [Theory]
    [MemberData(nameof(FailuresOfTurningTheRequestIntoACommand))]
    public async Task FailsWithTheFailureOfTurningTheRequestIntoACommandAsItIs(string failure, int status)
    {
        var exchange = Borrowing("""{"reader":"jane"}""");
        var exception = ExampleFailures.Of(failure);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest _, NoUser _) => throw exception, BorrowBookDecider));

        Assert.Same(exception, thrown);
        Assert.Equal(status, HttpApi.StatusFor(thrown));
        Assert.False(Handled.TryGetCommand<BorrowBook>(thrown, out _));
    }

    // An unknown outcome, or a view that did not catch up, before the command ran keeps its type and
    // its text, and is answered as any other internal failure, even after the application wrapped
    // it.
    [Theory]
    [InlineData("outcome unknown", "as it is")]
    [InlineData("outcome unknown", "within another exception")]
    [InlineData("outcome unknown", "within an aggregate")]
    [InlineData("not caught up", "as it is")]
    [InlineData("not caught up", "within another exception")]
    [InlineData("not caught up", "within an aggregate")]
    public async Task AnswersAFailureBeforeTheCommandRanAsAnInternalFailure(string failure, string wrapping)
    {
        var exchange = Borrowing("""{"reader":"jane"}""");
        var exception = ExampleFailures.Of(failure);

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest _, NoUser _) => throw exception, BorrowBookDecider));
        var answered = wrapping switch
        {
            "as it is" => thrown,
            "within another exception" => new InvalidOperationException("Registering the loan failed.", thrown),
            _ => new AggregateException(new InvalidOperationException("Registering the loan failed."), thrown),
        };
        await HttpApi.RespondErrorAsync(exchange.HttpContext, answered);

        Assert.Same(exception, thrown);
        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);
        Assert.Same(answered, Assert.Single(exchange.Logs, log => log.Id.Id == 100).Exception);
    }

    // An unknown outcome of executing the command is one of the command, which the caller has to
    // learn, so that it does not simply try again.
    [Fact]
    public async Task AnswersAnUnknownOutcomeOfExecutingTheCommandAsOne()
    {
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ReadEventsPath
            ? FakeDatabase.Events([])
            : FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"));
        var exchange = Borrowing("""{"reader":"jane"}""", new Store(fakeDatabase.CreateClient(), Source));

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest request, NoUser _) => new BorrowBook("/books/42", request.Reader), BorrowBookDecider));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal("The request may have succeeded, but its outcome is unknown.", exchange.Message);
        Assert.Same(exception, Assert.Single(exchange.Logs, log => log.Id.Id == 100).Exception);
    }

    // A handler of its own may wait for a view after the command, which is what HandleAsync is for.
    [Fact]
    public async Task AnswersAViewThatDidNotCatchUpAfterTheCommand()
    {
        var subject = UniqueNames.Subject("handle");
        var exchange = Borrowing("""{"reader":"jane"}""");

        var handled = await HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest request, NoUser _) => new BorrowBook(subject, request.Reader), BorrowBookDecider);
        var exception = await Assert.ThrowsAsync<NotCaughtUpException>(() =>
            new NeverCatchingUpView().WaitForWrittenAsync(handled.Events, TimeSpan.FromMilliseconds(1), TestContext.Current.CancellationToken));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal("The request succeeded, but its result is not visible yet.", exchange.Message);
    }

    [Fact]
    public async Task FailsWithTheCommandWhenTheStoreIsUnreachable()
    {
        var exchange = Borrowing("""{"reader":"jane"}""", new Store(new UnreachableDatabase().CreateClient(), Source));

        var exception = await Assert.ThrowsAsync<TransientException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest request, NoUser _) => new BorrowBook($"/books/generated-{request.Reader}", request.Reader), BorrowBookDecider));

        Assert.True(Handled.TryGetCommand<BorrowBook>(exception, out var command));
        Assert.Equal(new BorrowBook("/books/generated-jane", "jane"), command);
    }

    // An ID that cannot be part of a subject is a mistake of the application, and the failure still
    // carries the command, so that a handler can say what it tried to do.
    [Fact]
    public async Task FailsWithTheCommandWhenItsSubjectCannotBeBuilt()
    {
        var exchange = Borrowing("""{"id":"a/b"}""");

        var exception = await Assert.ThrowsAsync<ArgumentException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, ShelveRequest request, NoUser _) => new ShelveBook(request.Id), ShelveBookDecider));

        Assert.Equal(500, HttpApi.StatusFor(exception));
        Assert.True(Handled.TryGetCommand<ShelveBook>(exception, out var command));
        Assert.Equal("a/b", command.Id);
    }

    [Fact]
    public async Task HandsTheRequestItsBodyAndItsUserToTheFunctionThatTurnsThemIntoACommand()
    {
        var subject = UniqueNames.Subject("handle");
        var exchange = new Exchange(configureServices: services =>
            {
                services.AddHttpApi<string>((_, _) => Task.FromResult("golo"));
                services.AddSingleton(new Store(database.Client, Source));
            })
            .WithBody("application/json", """{"reader":"jane"}""");
        (HttpContext HttpContext, BorrowRequest Request, string User)? received = null;

        await HttpApi.HandleAsync(
            exchange.HttpContext,
            (HttpContext httpContext, BorrowRequest request, string user) =>
            {
                received = (httpContext, request, user);

                return new BorrowBook(subject, request.Reader);
            },
            BorrowBookDecider);

        Assert.Same(exchange.HttpContext, received?.HttpContext);
        Assert.Equal(new BorrowRequest("jane"), received?.Request);
        Assert.Equal("golo", received?.User);
    }

    // Without a function for the user, the request cannot be handled, whoever sends it, which is a
    // mistake of the application.
    [Fact]
    public async Task FailsWithoutAFunctionThatDeterminesTheUser()
    {
        var exchange = new Exchange(configureServices: services => services.AddSingleton(new Store(database.Client, Source)))
            .WithBody("application/json", """{"reader":"jane"}""");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (HttpContext _, BorrowRequest request, string user) => new BorrowBook("/books/42", user), BorrowBookDecider));

        Assert.Equal(
            "The HTTP API has no function that determines a user of type 'System.String'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.",
            exception.Message);
        Assert.Equal(500, HttpApi.StatusFor(exception));
    }

    // A missing argument is named before the user is determined, and answered as the mistake it is,
    // rather than as a failure that it caused later.
    [Fact]
    public async Task RefusesNullBeforeDeterminingTheUser()
    {
        var exchange = new Exchange().WithBody("application/json", """{"reader":"jane"}""");

        var exception = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            HttpApi.HandleAsync(exchange.HttpContext, (Func<HttpContext, BorrowRequest, string, BorrowBook>)null!, BorrowBookDecider));
        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Same(exception, Assert.Single(exchange.Logs, log => log.Id.Id == 100).Exception);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        var httpContext = Borrowing("{}").HttpContext;
        Func<HttpContext, BorrowRequest, NoUser, BorrowBook> toCommand = (_, request, _) => new BorrowBook("/books/42", request.Reader);
        Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>> toCommandAsync = (_, request, _, _) => Task.FromResult(new BorrowBook("/books/42", request.Reader));

        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(null!, toCommand, BorrowBookDecider));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(httpContext, (Func<HttpContext, BorrowRequest, NoUser, BorrowBook>)null!, BorrowBookDecider));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(httpContext, toCommand, (Decider<BorrowBook, Book>)null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(null!, toCommandAsync, BorrowBookDecider));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(httpContext, (Func<HttpContext, BorrowRequest, NoUser, CancellationToken, Task<BorrowBook>>)null!, BorrowBookDecider));
        await Assert.ThrowsAsync<ArgumentNullException>(() => HttpApi.HandleAsync(httpContext, toCommandAsync, (Decider<BorrowBook, Book>)null!));
    }

    private Exchange Borrowing(string body, Store? store = null) =>
        new Exchange(configureServices: services =>
            {
                services.AddPublicHttpApi();
                services.AddSingleton(store ?? new Store(database.Client, Source));
            })
            .WithBody("application/json", body);
}
