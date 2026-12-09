using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Npgsql;
using Xunit;

namespace ArchitectureKit.Tests;

// These tests run a transactional projection against a real PostgreSQL, built the way the
// documentation of projections shows: BeginAsync starts a database transaction and builds the
// handlers on it, and CommitAsync
// writes the checkpoint into the same transaction. The primary key of the table refuses an event
// that is applied twice, so that a repetition does not go unnoticed.
public class TransactionalProjectionWithPostgresTests(DatabaseFixture database, PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Source = "https://architecturekit.test";

    private const string Tables = """
        CREATE TABLE increments (event_id TEXT PRIMARY KEY, by INTEGER NOT NULL);
        CREATE TABLE checkpoint (id INTEGER PRIMARY KEY, event_id TEXT NOT NULL);
        """;

    [Fact]
    public async Task CatchingUpCommitsRowsAndCheckpointTogetherABatchAtATime()
    {
        var subject = UniqueNames.Subject("postgres");
        var ids = await SeedAsync(subject, 250);
        await using var dataSource = await postgres.CreateSchemaAsync(Tables, TestContext.Current.CancellationToken);
        var table = new IncrementTable(dataSource, batchSize: 100);

        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), table, TestContext.Current.CancellationToken);

        Assert.Equal(250, await table.CountRowsAsync());
        Assert.Equal(ids[249], await table.GetCheckpointAsync(TestContext.Current.CancellationToken));

        // Two full batches, then the incomplete final one.
        Assert.Equal(3, table.Commits);
    }

    [Fact]
    public async Task AFailureRollsBackTheBatchAndCatchingUpAgainGoesOnFromItsCheckpoint()
    {
        var subject = UniqueNames.Subject("postgres");
        var ids = await SeedAsync(subject, 250);
        await using var dataSource = await postgres.CreateSchemaAsync(Tables, TestContext.Current.CancellationToken);
        var table = new IncrementTable(dataSource, batchSize: 100);

        // A row that is already there makes the insert of the event at index 150 fail, in the
        // middle of the second batch.
        await table.InsertAsync(ids[150]);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() =>
            Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), table, TestContext.Current.CancellationToken));

        Assert.Equal(ids[150], exception.EventId);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);

        // The checkpoint of the first batch, the rows of the first batch and the one in the way,
        // and none of the second batch.
        Assert.Equal(ids[99], await table.GetCheckpointAsync(TestContext.Current.CancellationToken));
        Assert.Equal(100 + 1, await table.CountRowsAsync());

        await table.DeleteAsync(ids[150]);

        // Had the second batch left rows behind, or did catching up start over, the primary key
        // would refuse them now.
        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), table, TestContext.Current.CancellationToken);

        Assert.Equal(250, await table.CountRowsAsync());
        Assert.Equal(ids[249], await table.GetCheckpointAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ARestartResumesFromTheCheckpoint()
    {
        var subject = UniqueNames.Subject("postgres");
        await SeedAsync(subject, 3);
        await using var dataSource = await postgres.CreateSchemaAsync(Tables, TestContext.Current.CancellationToken);

        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), new IncrementTable(dataSource, batchSize: 100), TestContext.Current.CancellationToken);
        await SeedAsync(subject, 2);

        var restarted = new IncrementTable(dataSource, batchSize: 100);
        await Store().CatchUpTransactionalProjectionAsync(Subjects.Exact(subject), restarted, TestContext.Current.CancellationToken);

        Assert.Equal(5, await restarted.CountRowsAsync());

        // Only the two new events, in one batch.
        Assert.Equal(1, restarted.Commits);
    }

    [Fact]
    public async Task LiveEventsAreCommittedAtOnceWhateverTheBatchSize()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("postgres");
        await SeedAsync(subject, 3);
        await using var dataSource = await postgres.CreateSchemaAsync(Tables, TestContext.Current.CancellationToken);
        var table = new IncrementTable(dataSource, batchSize: 100);

        var run = Store().StartTransactionalProjection(Subjects.Exact(subject), table, cancellationToken: cancellation.Token);
        await run.CaughtUp.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(3, await table.CountRowsAsync());

        var written = await SeedAsync(subject, 1);

        // Another connection only sees the row once it is committed.
        await Eventually.HoldsAsync(async () => await table.CountRowsAsync() == 4);
        Assert.Equal(written[0], await table.GetCheckpointAsync(TestContext.Current.CancellationToken));

        // A batch that waited to fill up would keep its transaction open in between. The tests of
        // this class run one after the other, so no other transaction of theirs is open now.
        await using (var command = dataSource.CreateCommand("""
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND state LIKE 'idle in transaction%'
            """))
        {
            Assert.Equal(0L, await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
        }

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    private Store Store() => new(database.Client, Source);

    private async Task<string[]> SeedAsync(string subject, int count)
    {
        var written = await database.Client.WriteEventsAsync(
            Enumerable.Range(0, count).Select(_ => new EventCandidate(Source, subject, Incremented.EventType, JsonSerializer.SerializeToElement(new Incremented(1), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

        return [.. written.Select(@event => @event.Id)];
    }

    // A transactional projection that writes every increment into a table, and the ID of the last
    // event into another one.
    private sealed class IncrementTable(NpgsqlDataSource dataSource, int batchSize) : ITransactionalProjection
    {
        private int _commits;

        public int Commits => _commits;

        public int CatchUpBatchSize => batchSize;

        public async Task<string?> GetCheckpointAsync(CancellationToken cancellationToken)
        {
            await using var command = dataSource.CreateCommand("SELECT event_id FROM checkpoint");

            return await command.ExecuteScalarAsync(cancellationToken) as string;
        }

        public async Task<ITransaction> BeginAsync(CancellationToken cancellationToken)
        {
            var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            try
            {
                return new Transaction(this, connection, await connection.BeginTransactionAsync(cancellationToken));
            }
            catch
            {
                await connection.DisposeAsync();

                throw;
            }
        }

        public async Task<long> CountRowsAsync()
        {
            await using var command = dataSource.CreateCommand("SELECT count(*) FROM increments");

            return (long)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken) ?? 0L);
        }

        public async Task InsertAsync(string eventId)
        {
            await using var command = dataSource.CreateCommand("INSERT INTO increments (event_id, by) VALUES ($1, 0)");
            command.Parameters.Add(new NpgsqlParameter { Value = eventId });
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        public async Task DeleteAsync(string eventId)
        {
            await using var command = dataSource.CreateCommand("DELETE FROM increments WHERE event_id = $1");
            command.Parameters.Add(new NpgsqlParameter { Value = eventId });
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        private sealed class Transaction : ITransaction
        {
            private readonly IncrementTable _table;

            private readonly NpgsqlConnection _connection;

            private readonly NpgsqlTransaction _transaction;

            private readonly TypedProjection _projection;

            public Transaction(IncrementTable table, NpgsqlConnection connection, NpgsqlTransaction transaction)
            {
                _table = table;
                _connection = connection;
                _transaction = transaction;
                _projection = new TypedProjection().On<Incremented>(async (envelope, cancellationToken) =>
                {
                    await using var command = new NpgsqlCommand("INSERT INTO increments (event_id, by) VALUES ($1, $2)", _connection, _transaction);
                    command.Parameters.Add(new NpgsqlParameter { Value = envelope.Id });
                    command.Parameters.Add(new NpgsqlParameter { Value = envelope.Data.By });
                    await command.ExecuteNonQueryAsync(cancellationToken);
                });
            }

            public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => _projection.ApplyAsync(@event, cancellationToken);

            // A transaction that is disposed without a commit is rolled back, so a failing insert of
            // the checkpoint needs no rollback of its own.
            public async Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                await using (var command = new NpgsqlCommand(
                    "INSERT INTO checkpoint (id, event_id) VALUES (1, $1) ON CONFLICT (id) DO UPDATE SET event_id = excluded.event_id",
                    _connection,
                    _transaction))
                {
                    command.Parameters.Add(new NpgsqlParameter { Value = lastEventId });
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                await _transaction.CommitAsync(cancellationToken);
                Interlocked.Increment(ref _table._commits);
            }

            public Task RollbackAsync(CancellationToken cancellationToken) => _transaction.RollbackAsync(cancellationToken);

            public async ValueTask DisposeAsync()
            {
                await _transaction.DisposeAsync();
                await _connection.DisposeAsync();
            }
        }
    }

    public sealed record Incremented(int By) : IEvent<Incremented>
    {
        public static string EventType => "io.architecturekit.test.postgres.incremented";
    }
}
