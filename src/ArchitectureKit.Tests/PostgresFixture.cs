using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace ArchitectureKit.Tests;

// One PostgreSQL serves the tests of a transactional projection against a real database, as in the
// Go port. Every test works on tables in a schema of its own, so that no test sees the rows of
// another one.
public sealed class PostgresFixture : IAsyncLifetime
{
    private static int s_schemas;

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
    }

    // Creates a schema of its own with the tables of the given statement, and returns a data source
    // whose connections work in it.
    public async Task<NpgsqlDataSource> CreateSchemaAsync(string tables, CancellationToken cancellationToken)
    {
        var schema = $"test_{Interlocked.Increment(ref s_schemas)}";

        await using (var admin = NpgsqlDataSource.Create(_container.GetConnectionString()))
        {
            await using var command = admin.CreateCommand($"CREATE SCHEMA {schema}; SET search_path TO {schema}; {tables}");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(_container.GetConnectionString()) { SearchPath = schema }.ConnectionString);
    }
}
