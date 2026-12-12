using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class ProjectionExtensionsTests
{
    [Fact]
    public async Task DrivesAProjection()
    {
        var applied = new List<string>();
        var projection = Projection.From((@event, _) =>
        {
            applied.Add($"{@event.Type} {@event.Id}");

            return Task.CompletedTask;
        });

        await projection.ProjectAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed()));

        Assert.Equal([$"{Opened.EventType} 0", $"{Closed.EventType} 1"], applied);
    }

    [Fact]
    public async Task DrivesATypedProjection()
    {
        var owners = new List<string>();
        var projection = new TypedProjection().On<Opened>(envelope => owners.Add(envelope.Data.Owner));

        await projection.ProjectAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed(), new Opened("jane")));

        Assert.Equal(["golo", "jane"], owners);
    }

    // A projection gets the events of every subject, among them events of types the state has no
    // rule for, which would make stepping fail. So it steps only the events of the subjects of the
    // state, which a subject scheme tells apart from the others.
    [Fact]
    public async Task StepsOnlyTheEventsOfTheSubjectsOfAState()
    {
        var accountSubjects = new SubjectScheme("/accounts/{accountId}");
        var accountState = new State<Account>(new Account(null)).Evolve<Opened>((_, opened) => new Account(opened.Owner));
        var accounts = new Dictionary<string, Account>();
        var projection = Projection.From((@event, _) =>
        {
            if (accountSubjects.TryGetValue(@event.Subject, "accountId", out var accountId))
            {
                accounts[accountId] = accountState.StepStored(accounts.GetValueOrDefault(accountId) ?? accountState.Replay(), @event);
            }

            return Task.CompletedTask;
        });

        await projection.ProjectAsync(
            Stored.Event("/accounts/1", "0", new Opened("golo")),
            Stored.Event("/owners/7", "1", "io.architecturekit.test.projection-extensions.owner-registered", new JsonObject()),
            Stored.Event("/accounts/2", "2", new Opened("jane")));

        Assert.Equal(new Dictionary<string, Account> { ["1"] = new("golo"), ["2"] = new("jane") }, accounts);
    }

    // A test that hands over events from the middle of a history finds the event by its ID, not by
    // its position.
    [Fact]
    public async Task NamesTheEventItFailsAtByItsId()
    {
        var failure = new InvalidOperationException("Closing is not supported.");
        var projection = Projection.From((@event, _) => @event.Type == Closed.EventType ? throw failure : Task.CompletedTask);

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            projection.ProjectAsync(Stored.EventsAt("/accounts/1", 41, DateTimeOffset.UnixEpoch, new Opened("golo"), new Closed())));

        Assert.Equal("Applying the event '42' failed: Closing is not supported.", exception.Message);
        Assert.Same(failure, exception.InnerException);
    }

    [Fact]
    public async Task ReportsDataThatDoesNotMatch()
    {
        var projection = new TypedProjection().On<Opened>(_ => { });

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            projection.ProjectAsync(Stored.Event("/accounts/1", "0", Opened.EventType, new JsonObject { ["owner"] = 42 })));

        Assert.Equal($"Applying the event '0' failed: The data of the event '0' of the type '{Opened.EventType}' cannot be read.", exception.Message);
        Assert.IsType<PermanentException>(exception.InnerException);
    }

    // .NET tells no bug from a failure, so a bug in a projection fails the test alike, naming the
    // event.
    [Fact]
    public async Task ReportsABugOfTheProjectionNamingTheEvent()
    {
        Dictionary<string, string>? owners = null;
        var projection = Projection.From((@event, _) =>
        {
            // The null-forgiving operator makes the bug that this test is about.
            owners![@event.Id] = @event.Subject;

            return Task.CompletedTask;
        });

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => projection.ProjectAsync(Stored.Event("/accounts/1", "42", new Opened("golo"))));

        Assert.StartsWith("Applying the event '42' failed: ", exception.Message, StringComparison.Ordinal);
        Assert.IsType<NullReferenceException>(exception.InnerException);
    }

    [Fact]
    public async Task StopsAtTheFirstEventItFailsAt()
    {
        var applied = new List<string>();
        var projection = Projection.From((@event, _) =>
        {
            applied.Add(@event.Id);

            return @event.Id == "1" ? throw new InvalidOperationException("The view is broken.") : Task.CompletedTask;
        });

        await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            projection.ProjectAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed(), new Opened("jane"))));

        Assert.Equal(["0", "1"], applied);
    }

    // There is nothing to stop in a test, so the projection is handed a token that is never
    // canceled, as a test of a projection without a store would hand it.
    [Fact]
    public async Task HandsATokenThatCannotBeCanceled()
    {
        var tokens = new List<CancellationToken>();
        var table = new OwnerTable();
        var projection = Projection.From((_, cancellationToken) =>
        {
            tokens.Add(cancellationToken);

            return Task.CompletedTask;
        });

        await projection.ProjectAsync(Stored.Event("/accounts/1", "0", new Opened("golo")));
        await table.ProjectTransactionalAsync(Stored.Event("/accounts/1", "0", new Opened("golo")));

        Assert.All([.. tokens, .. table.Tokens], token => Assert.False(token.CanBeCanceled));
    }

    [Fact]
    public async Task AppliesWithinOneTransaction()
    {
        var table = new OwnerTable();

        await table.ProjectTransactionalAsync(Stored.Events("/accounts/1", new Opened("golo"), new Opened("jane")));

        Assert.Equal(["begin", "apply 0", "apply 1", "commit 1", "dispose"], table.Log);
    }

    [Fact]
    public async Task BeginsNothingWithoutEvents()
    {
        var table = new OwnerTable();

        await table.ProjectTransactionalAsync();

        Assert.Empty(table.Log);
    }

    [Fact]
    public async Task RollsBackOnARefusalNamingTheEventByItsId()
    {
        var table = new OwnerTable();

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            table.ProjectTransactionalAsync(Stored.EventsAt("/accounts/1", 41, DateTimeOffset.UnixEpoch, new Opened("golo"), new Closed())));

        Assert.Equal("Applying the event '42' failed: Only openings, please.", exception.Message);
        Assert.IsType<InvalidOperationException>(exception.InnerException);
        Assert.Equal(["begin", "apply 41", "rollback", "dispose"], table.Log);
    }

    // A failing rollback is reported alongside the failure that caused it, never instead of it.
    [Fact]
    public async Task ReportsAFailingRollbackAlongsideTheFailure()
    {
        var table = new OwnerTable { RollbackFailure = new InvalidOperationException("Rolling back did not work either.") };

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            table.ProjectTransactionalAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed())));

        Assert.Equal("Applying the event '1' failed: Only openings, please. Rolling back failed as well: Rolling back did not work either.", exception.Message);
        Assert.Equal("Only openings, please.", exception.InnerException?.Message);
        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], table.Log);
    }

    // Disposing of the transaction is part of rolling it back, as the store does it, so a failing
    // dispose is reported alongside the failure that caused the rollback as well, and the
    // transaction is disposed of once.
    [Fact]
    public async Task ReportsAFailingDisposeAfterARefusalAlongsideTheFailure()
    {
        var table = new OwnerTable { DisposeFailure = new InvalidOperationException("Disposing did not work either.") };

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() =>
            table.ProjectTransactionalAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed())));

        Assert.Equal("Applying the event '1' failed: Only openings, please. Rolling back failed as well: Disposing did not work either.", exception.Message);
        Assert.Equal("Only openings, please.", exception.InnerException?.Message);
        Assert.Equal(["begin", "apply 0", "rollback", "dispose"], table.Log);
    }

    [Fact]
    public async Task ReportsAFailingBegin()
    {
        var failure = new InvalidOperationException("There is no connection.");
        var table = new OwnerTable { BeginFailure = failure };

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => table.ProjectTransactionalAsync(Stored.Event("/accounts/1", "0", new Opened("golo"))));

        Assert.Equal("Beginning a transaction failed: There is no connection.", exception.Message);
        Assert.Same(failure, exception.InnerException);
    }

    // A transaction whose commit failed may be committed after all, so it is not rolled back.
    [Fact]
    public async Task ReportsAFailingCommit()
    {
        var failure = new InvalidOperationException("The disk is full.");
        var table = new OwnerTable { CommitFailure = failure };

        var exception = await Assert.ThrowsAsync<ExpectationFailedException>(() => table.ProjectTransactionalAsync(Stored.Event("/accounts/1", "0", new Opened("golo"))));

        Assert.Equal("Committing the transaction failed: The disk is full.", exception.Message);
        Assert.Same(failure, exception.InnerException);
        Assert.Equal(["begin", "apply 0", "dispose"], table.Log);
    }

    [Fact]
    public async Task DrivesTypedHandlersBuiltPerTransaction()
    {
        var table = new TypedOwnerTable();

        await table.ProjectTransactionalAsync(Stored.Events("/accounts/1", new Opened("golo"), new Closed(), new Opened("jane")));

        Assert.Equal(["golo", "jane"], table.Committed);
    }

    // Driving a projection that is transactional as well like a plain one would apply its events
    // outside of its transactions, which is not what runs once the store drives it.
    [Fact]
    public async Task FailsForAProjectionThatIsTransactionalAsWell()
    {
        const string Message = "The projection is transactional as well, and driving it like this would apply its events outside of its transactions, so use ProjectTransactionalAsync instead.";

        foreach (IProjection projection in new IProjection[] { new TransactionalAsWell.Plain(), new TransactionalAsWell.Resumable() })
        {
            var failure = await Assert.ThrowsAsync<ExpectationFailedException>(() => projection.ProjectAsync(Stored.Event("/accounts/1", "0", new Opened("golo"))));

            Assert.Equal(Message, failure.Message);
            Assert.Null(failure.InnerException);
        }
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        var projection = Projection.From((_, _) => Task.CompletedTask);
        var table = new OwnerTable();
        IEnumerable<Event> withNull = [Stored.Event("/accounts/1", "0", new Opened("golo")), null!];

        await Assert.ThrowsAsync<ArgumentNullException>(() => ((IProjection)null!).ProjectAsync());
        await Assert.ThrowsAsync<ArgumentNullException>(() => projection.ProjectAsync((IEnumerable<Event>)null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ((ITransactionalProjection)null!).ProjectTransactionalAsync());
        await Assert.ThrowsAsync<ArgumentNullException>(() => table.ProjectTransactionalAsync((IEnumerable<Event>)null!));

        var applying = await Assert.ThrowsAsync<ArgumentException>(() => projection.ProjectAsync(withNull));
        var applyingTransactionally = await Assert.ThrowsAsync<ArgumentException>(() => table.ProjectTransactionalAsync(withNull));

        Assert.Equal("events", applying.ParamName);
        Assert.StartsWith("The events hold an event that is null.", applyingTransactionally.Message, StringComparison.Ordinal);
        Assert.Empty(table.Log);
    }

    // Records what happens to its transactions, and refuses every event but an opening.
    private sealed class OwnerTable : ITransactionalProjection
    {
        public List<string> Log { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Exception? BeginFailure { get; init; }

        public Exception? CommitFailure { get; init; }

        public Exception? RollbackFailure { get; init; }

        public Exception? DisposeFailure { get; init; }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken)
        {
            Tokens.Add(cancellationToken);
            if (BeginFailure is not null)
            {
                throw BeginFailure;
            }

            Log.Add("begin");

            return Task.FromResult<ITransaction>(new Transaction(this));
        }

        private sealed class Transaction(OwnerTable table) : ITransaction
        {
            public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
            {
                table.Tokens.Add(cancellationToken);
                if (@event.Type != Opened.EventType)
                {
                    throw new InvalidOperationException("Only openings, please.");
                }

                table.Log.Add($"apply {@event.Id}");

                return Task.CompletedTask;
            }

            public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                table.Tokens.Add(cancellationToken);
                if (table.CommitFailure is not null)
                {
                    throw table.CommitFailure;
                }

                table.Log.Add($"commit {lastEventId}");

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken)
            {
                table.Log.Add("rollback");

                return table.RollbackFailure is null ? Task.CompletedTask : throw table.RollbackFailure;
            }

            public ValueTask DisposeAsync()
            {
                table.Log.Add("dispose");

                return table.DisposeFailure is null ? ValueTask.CompletedTask : throw table.DisposeFailure;
            }
        }
    }

    // Builds the handlers of every transaction anew, so that they write into that transaction.
    private sealed class TypedOwnerTable : ITransactionalProjection
    {
        public List<string> Committed { get; } = [];

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ITransaction>(new Transaction(this));

        private sealed class Transaction : ITransaction
        {
            private readonly TypedOwnerTable _table;

            private readonly List<string> _pending = [];

            private readonly TypedProjection _projection;

            public Transaction(TypedOwnerTable table)
            {
                _table = table;
                _projection = new TypedProjection().On<Opened>(envelope => _pending.Add(envelope.Data.Owner));
            }

            public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => _projection.ApplyAsync(@event, cancellationToken);

            public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                _table.Committed.AddRange(_pending);

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }
    }

    // The state of an account, which a projection of stored events steps.
    public sealed record Account(string? Owner);

    public sealed record Opened(string Owner) : IEvent<Opened>
    {
        public static string EventType => "io.architecturekit.test.projection-extensions.opened";
    }

    public sealed record Closed : IEvent<Closed>
    {
        public static string EventType => "io.architecturekit.test.projection-extensions.closed";
    }
}
