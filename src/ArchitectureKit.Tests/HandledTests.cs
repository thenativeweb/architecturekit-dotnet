using System;
using System.Collections.Generic;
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
