using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Xunit;

namespace ArchitectureKit.Tests;

public class HandledTests
{
    public sealed record BorrowBook(string Subject, string Reader) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions { get; } = [Precondition.OnStateRead()];
    }

    public sealed record ReturnBook(string Subject) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions { get; } = [Precondition.OnStateRead()];
    }

    private static readonly BorrowBook Command = new("/books/42", "jane");

    [Fact]
    public void GetsTheCommandThatAFailureCarries()
    {
        var exception = Handled.Attach(new DomainException("The book is already borrowed."), Command);

        Assert.True(Handled.TryGetCommand<BorrowBook>(exception, out var command));
        Assert.Same(Command, command);
    }

    // The application may wrap the failure, so the command is found wherever the failure is.
    [Fact]
    public void GetsTheCommandFromAFailureWithinAnother()
    {
        var failure = Handled.Attach(new TransientException("The database is unavailable."), Command);

        Assert.True(Handled.TryGetCommand<BorrowBook>(new InvalidOperationException("Borrowing failed.", failure), out var inner));
        Assert.Same(Command, inner);

        Assert.True(Handled.TryGetCommand<BorrowBook>(new AggregateException(new InvalidOperationException(), failure), out var aggregated));
        Assert.Same(Command, aggregated);
    }

    [Fact]
    public void GetsTheCommandFromAFailureThatWasRethrown()
    {
        var failure = Handled.Attach(new DomainException("The book is already borrowed."), Command);

        var rethrown = Assert.Throws<DomainException>(() => ExceptionDispatchInfo.Capture(failure).Throw());

        Assert.True(Handled.TryGetCommand<BorrowBook>(rethrown, out var command));
        Assert.Same(Command, command);
    }

    [Fact]
    public async Task GetsTheCommandFromAFailureThatCameFromAnotherTask()
    {
        var failure = await Assert.ThrowsAsync<DomainException>(() =>
            Task.Run(() => throw Handled.Attach(new DomainException("The book is already borrowed."), Command), TestContext.Current.CancellationToken));

        Assert.True(Handled.TryGetCommand<BorrowBook>(failure, out var command));
        Assert.Same(Command, command);
    }

    [Fact]
    public void GetsTheCommandOfEveryFailureThatGotOneConcurrently()
    {
        var commands = Enumerable.Range(0, 1000).Select(index => new BorrowBook($"/books/{index}", "jane")).ToArray();
        var failures = new Exception[commands.Length];

        Parallel.For(0, commands.Length, index => failures[index] = Handled.Attach(new DomainException("The book is already borrowed."), commands[index]));

        for (var index = 0; index < commands.Length; index++)
        {
            Assert.True(Handled.TryGetCommand<BorrowBook>(failures[index], out var command));
            Assert.Same(commands[index], command);
        }
    }

    // A failure that is shared between requests carries the command of the request that came last,
    // as the remarks of TryGetCommand say.
    [Fact]
    public void GetsTheCommandThatASharedFailureGotLast()
    {
        var failure = new DomainException("The book is already borrowed.");
        var later = new BorrowBook("/books/23", "john");

        Handled.Attach(failure, Command);
        Handled.Attach(failure, later);

        Assert.True(Handled.TryGetCommand<BorrowBook>(failure, out var command));
        Assert.Same(later, command);
    }

    // A command that is null, as an application without nullable reference types can make one, is
    // none, also for a failure that carried another one before.
    [Fact]
    public void GetsNoCommandFromAFailureThatGotNullLast()
    {
        var failure = Handled.Attach(new DomainException("The book is already borrowed."), Command);

        Handled.Attach<BorrowBook?>(failure, null);

        Assert.False(Handled.TryGetCommand<BorrowBook>(failure, out var command));
        Assert.Null(command);
    }

    // Error reporters and loggers write out the data of an exception, so the command, which may hold
    // personal data of the request, is not kept there.
    [Fact]
    public void LeavesTheDataOfTheFailureEmpty()
    {
        var exception = Handled.Attach(new DomainException("The book is already borrowed."), Command);

        Assert.Empty(exception.Data);
    }

    [Fact]
    public void GetsNoCommandFromAFailureWithoutOne()
    {
        Assert.False(Handled.TryGetCommand<BorrowBook>(new DomainException("The book is already borrowed."), out var command));
        Assert.Null(command);
    }

    [Fact]
    public void GetsNoCommandOfAnotherType()
    {
        var exception = Handled.Attach(new DomainException("The book is already borrowed."), Command);

        Assert.False(Handled.TryGetCommand<ReturnBook>(exception, out var command));
        Assert.Null(command);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForTheFailure()
    {
        Assert.Throws<ArgumentNullException>(() => Handled.TryGetCommand<BorrowBook>(null!, out _));
    }
}
