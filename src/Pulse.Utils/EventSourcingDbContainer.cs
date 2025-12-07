using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;

namespace Pulse.Utils;

public class EventSourcingDbContainer
{
    private readonly string _apiToken;
    private readonly IContainer _container;
    private readonly ushort _port;

    private EventSourcingDbContainer(
        EventSourcingDbOptions options,
        bool randomizeHostPort
    )
    {
        _apiToken = options.ApiToken;
        _port = (ushort)options.BaseUrl.Port;

        _container = new ContainerBuilder()
            .WithImage("thenativeweb/eventsourcingdb:latest")
            .WithPortBinding(_port, randomizeHostPort)
            .WithResourceMapping("private-key.pem", "/")
            .WithCommand(
                "run",
                $"--api-token={_apiToken}",
                $"--http-port={_port}",
                "--data-directory-temporary",
                "--http-enabled",
                "--https-enabled=false",
                "--with-ui",
                "--signing-key-file=/private-key.pem"
            )
            .WithWaitStrategy(
                Wait.ForUnixContainer()
                    .UntilHttpRequestIsSucceeded(request =>
                        request.ForPort(_port)
                            .ForPath("/api/v1/ping")
                    )
            )
            .WithCleanUp(true)
            .Build();
    }

    public static EventSourcingDbContainer FromConfiguration(
        IConfiguration configuration,
        bool randomizeHostPort = false
    )
    {
        var eventSourcingDbOptions =
            configuration.GetSection("EventSourcingDb").Get<EventSourcingDbOptions>()
            ?? throw new InvalidOperationException("EventSourcingDb options are not configured.");

        return new EventSourcingDbContainer(eventSourcingDbOptions, randomizeHostPort);
    }

    public Action<EventSourcingDbOptions> ConfigureOptions =>
        options =>
        {
            options.BaseUrl = new UriBuilder(options.BaseUrl) { Port = _container.GetMappedPublicPort(_port) }.Uri;
            options.ApiToken = _apiToken;
        };

    public async Task Start(CancellationToken cancellationToken = default)
        => await _container.StartAsync(cancellationToken);

    public async ValueTask DisposeAsync() => await _container.DisposeAsync();
}

