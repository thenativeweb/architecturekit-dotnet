using DotNet.Testcontainers.Builders;
using Microsoft.Extensions.Configuration;

namespace Pulse.Utils.TestContainers;

public class MongoDbContainer : TestContainer<PostgreSqlConnectionOptions>
{
    public MongoDbContainer(
        IConfiguration configuration
    ) : base(configuration, "MongoDb")
    {
        Port = (ushort)new Uri(Options.Url).Port;

        Container = new ContainerBuilder()
            .WithImage("mongo:8")
            .WithPortBinding(Port, RandomizeHostPort)
            .WithEnvironment("MONGO_INITDB_ROOT_USERNAME", "mongodb")
            .WithEnvironment("MONGO_INITDB_ROOT_PASSWORD", "secret4")
            .WithCleanUp(true)
            .Build();
    }

    public Action<MongoDbConnectionOptions> ConfigureOptions =>
        options =>
        {
            options.Url = new UriBuilder(options.Url) { Port = Container.GetMappedPublicPort(Port) }.ToString();
        };
}
