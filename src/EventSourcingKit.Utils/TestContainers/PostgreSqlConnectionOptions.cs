namespace EventSourcingKit.Utils.TestContainers;

public sealed class PostgreSqlConnectionOptions
{
    public required string Url { get; set; }

    public required string Database { get; init; }
}
