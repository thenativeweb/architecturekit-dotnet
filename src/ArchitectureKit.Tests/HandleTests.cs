using System;
using System.Collections.Generic;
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

    // An unknown outcome before the command ran is no outcome of the command, so it is answered as
    // any other internal failure.
    [Fact]
    public async Task MarksAnUnknownOutcomeOfTurningTheRequestIntoACommandAsBeforeRunning()
    {
        var exchange = Borrowing("""{"reader":"jane"}""");

        var exception = await Assert.ThrowsAsync<OutcomeUnknownException>(() =>
            HttpApi.HandleAsync(
                exchange.HttpContext,
                (HttpContext _, BorrowRequest _, NoUser _) => throw new OutcomeUnknownException("The ID service did not answer."),
                BorrowBookDecider));

        await HttpApi.RespondErrorAsync(exchange.HttpContext, exception);

        Assert.Equal(500, exchange.Status);
        Assert.Equal("An internal server error occurred.", exchange.Message);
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

    private Exchange Borrowing(string body) =>
        new Exchange(configureServices: services =>
            {
                services.AddPublicHttpApi();
                services.AddSingleton(new Store(database.Client, Source));
            })
            .WithBody("application/json", body);
}
