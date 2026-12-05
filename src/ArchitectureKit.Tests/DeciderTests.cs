using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ArchitectureKit.Tests;

public class DeciderTests
{
    private static readonly State<Book> _bookState =
        new State<Book>(new Book(null))
            .Evolve<BookBorrowed>((_, borrowed) => new Book(borrowed.Reader));

    // The types of the command and the state come from the arguments, so that none of them has to
    // be given.
    [Fact]
    public async Task DecidesOnTheGivenStateWithTheGivenFunction()
    {
        var borrowBook = Decider.For(_bookState, (BorrowBook command, Book book) =>
            book.Reader is null
                ? [new BookBorrowed(command.Reader)]
                : throw new DomainException($"The book is already borrowed by {book.Reader}."));

        Assert.Same(_bookState, borrowBook.State);
        Assert.Equal(
            [new BookBorrowed("jane")],
            await borrowBook.DecideAsync(new BorrowBook("jane"), new Book(null), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DecidesAsynchronouslyWithTheTokenOfTheCaller()
    {
        using var cancellation = new CancellationTokenSource();
        CancellationToken? passed = null;

        var borrowBook = Decider.For(_bookState, async (BorrowBook command, Book book, CancellationToken cancellationToken) =>
        {
            passed = cancellationToken;
            await Task.Yield();

            return (IReadOnlyList<IEvent>)[new BookBorrowed(command.Reader)];
        });

        Assert.Same(_bookState, borrowBook.State);
        Assert.Equal([new BookBorrowed("jane")], await borrowBook.DecideAsync(new BorrowBook("jane"), new Book(null), cancellation.Token));
        Assert.Equal(cancellation.Token, passed);
    }

    // A refusal is an answer of the decision, which reaches the caller exactly as it is.
    [Fact]
    public async Task LetsTheExceptionOfTheDecisionPassUnchanged()
    {
        var refusal = new DomainException("The book is already borrowed.");

        var synchronous = Decider.For<BorrowBook, Book>(_bookState, (_, _) => throw refusal);
        var asynchronous = Decider.For<BorrowBook, Book>(_bookState, (_, _, _) => Task.FromException<IReadOnlyList<IEvent>>(refusal));

        Assert.Same(refusal, await Assert.ThrowsAsync<DomainException>(() => synchronous.DecideAsync(new BorrowBook("jane"), new Book("john"), TestContext.Current.CancellationToken)));
        Assert.Same(refusal, await Assert.ThrowsAsync<DomainException>(() => asynchronous.DecideAsync(new BorrowBook("jane"), new Book("john"), TestContext.Current.CancellationToken)));
    }

    // An exception of a synchronous decision is part of the task, as it is for an asynchronous one,
    // so that a caller sees it only when it awaits the task.
    [Fact]
    public void ReturnsTheExceptionOfASynchronousDecisionInTheTask()
    {
        var decider = Decider.For<BorrowBook, Book>(_bookState, (_, _) => throw new DomainException("The book is already borrowed."));

        var decision = decider.DecideAsync(new BorrowBook("jane"), new Book("john"), TestContext.Current.CancellationToken);

        Assert.True(decision.IsFaulted);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var decider = Decider.For<BorrowBook, Book>(_bookState, (_, _) => []);

        Assert.Throws<ArgumentNullException>(() => Decider.For<BorrowBook, Book>(null!, (_, _) => []));
        Assert.Throws<ArgumentNullException>(() => Decider.For<BorrowBook, Book>(null!, (_, _, _) => Task.FromResult<IReadOnlyList<IEvent>>([])));
        Assert.Throws<ArgumentNullException>(() => Decider.For(_bookState, (Func<BorrowBook, Book, IReadOnlyList<IEvent>>)null!));
        Assert.Throws<ArgumentNullException>(() => Decider.For(_bookState, (Func<BorrowBook, Book, CancellationToken, Task<IReadOnlyList<IEvent>>>)null!));

        // The command is checked before the decision starts, so the exception is thrown rather than
        // returned in the task.
        Assert.Throws<ArgumentNullException>(() => { _ = decider.DecideAsync(null!, new Book(null), TestContext.Current.CancellationToken); });
    }

    public sealed record Book(string? Reader);

    public sealed record BorrowBook(string Reader) : ICommand
    {
        public string Subject => "/books/42";

        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.book-borrowed";
    }
}
