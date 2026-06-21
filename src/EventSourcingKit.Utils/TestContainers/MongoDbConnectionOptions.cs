namespace EventSourcingKit.Utils.TestContainers;

public sealed class MongoDbConnectionOptions
{
    public required string Url { get; set; }

    public required string Database { get; init; }
}

