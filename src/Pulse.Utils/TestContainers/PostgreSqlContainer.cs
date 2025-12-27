using DotNet.Testcontainers.Builders;
using Microsoft.Extensions.Configuration;

namespace Pulse.Utils.TestContainers;

public class PostgreSqlContainer : TestContainer<PostgreSqlConnectionOptions>
{
    public PostgreSqlContainer(
        IConfiguration configuration
    ) : base(configuration, "PostgreSql")
    {
        Port = (ushort)new Uri(Options.Url).Port;

        Container = new ContainerBuilder()
            .WithImage("postgres:17")
            .WithPortBinding(Port, RandomizeHostPort)
            .WithEnvironment("POSTGRES_USER", "user")
            .WithEnvironment("POSTGRES_PASSWORD", "secret3")
            .WithWaitStrategy(Wait.ForUnixContainer().AddCustomWaitStrategy(new WaitUntilSecondsElapsed(2000)))
            .WithCleanUp(true)
            .Build();
    }

    public Action<PostgreSqlConnectionOptions> ConfigureOptions =>
        options =>
        {
            options.Url = new UriBuilder(options.Url) { Port = Container.GetMappedPublicPort(Port) }.ToString();
        };
}
