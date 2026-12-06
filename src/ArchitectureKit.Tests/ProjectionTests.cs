using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class ProjectionTests
{
    [Fact]
    public async Task AppliesEveryEventWithTheFunction()
    {
        var applied = new List<string>();
        using var cancellation = new CancellationTokenSource();
        var tokens = new List<CancellationToken>();
        var projection = Projection.From((@event, cancellationToken) =>
        {
            applied.Add(@event.Id);
            tokens.Add(cancellationToken);

            return Task.CompletedTask;
        });

        await projection.ApplyAsync(Stored.Event("/books/42", "0", new BookAcquired("2001")), cancellation.Token);
        await projection.ApplyAsync(Stored.Event("/books/42", "1", new BookAcquired("2010")), cancellation.Token);

        Assert.Equal(["0", "1"], applied);
        Assert.All(tokens, token => Assert.Equal(cancellation.Token, token));
    }

    [Fact]
    public async Task HandsOnTheExceptionOfTheFunctionUnchanged()
    {
        var failure = new InvalidOperationException("The shelf is full.");
        var projection = Projection.From((_, _) => throw failure);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            projection.ApplyAsync(Stored.Event("/books/42", "0", new BookAcquired("2001")), TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => Projection.From(null!));
    }

    // A projection that announces no batch size catches up one event at a time, which is the safe
    // choice and works for projections that are not idempotent.
    [Fact]
    public void CatchesUpOneEventAtATimeUnlessItSaysOtherwise()
    {
        IResumableProjection resumable = new Resumable();
        ITransactionalProjection transactional = new Transactional();

        Assert.Equal(1, resumable.CatchUpBatchSize);
        Assert.Equal(1, transactional.CatchUpBatchSize);
    }

    // A transaction that holds nothing to release needs no DisposeAsync of its own.
    [Fact]
    public async Task DisposesOfATransactionWithoutAnythingToRelease()
    {
        await using ITransaction transaction = new Transaction();

        Assert.NotNull(transaction);
    }

    private sealed class Resumable : IResumableProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class Transactional : ITransactionalProjection
    {
        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ITransaction>(new Transaction());
    }

    private sealed class Transaction : ITransaction
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CommitAsync(string lastEventId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.projection.book-acquired";
    }
}
