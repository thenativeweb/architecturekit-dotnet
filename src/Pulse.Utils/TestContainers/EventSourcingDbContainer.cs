using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace Pulse.Utils.TestContainers;

public class EventSourcingDbContainer : TestContainer<EventSourcingDbOptions>
{
    private readonly string _apiToken;

    public EventSourcingDbContainer(
        IConfiguration configuration
    ) : base(configuration, "EventSourcingDb")
    {
        _apiToken = Options.ApiToken;
        Port = (ushort)Options.BaseUrl.Port;

        Container = new ContainerBuilder()
            .WithImage("thenativeweb/eventsourcingdb:1.2.0")
            .WithPortBinding(Port, RandomizeHostPort)
            .WithResourceMapping("private-key.pem", "/")
            .WithCommand(
                "run",
                $"--api-token={_apiToken}",
                $"--http-port={Port}",
                "--data-directory-temporary",
                "--http-enabled",
                "--https-enabled=false",
                "--with-ui",
                "--signing-key-file=/private-key.pem"
            )
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request =>
                        request.ForPort(Port)
                            .ForPath("/api/v1/ping")
                    )
            )
            .WithCleanUp(true)
            .Build();
    }

    public Action<EventSourcingDbOptions> ConfigureOptions =>
        options =>
        {
            options.BaseUrl = new UriBuilder(options.BaseUrl) { Port = Container.GetMappedPublicPort(Port) }.Uri;
            options.ApiToken = _apiToken;
        };
}
