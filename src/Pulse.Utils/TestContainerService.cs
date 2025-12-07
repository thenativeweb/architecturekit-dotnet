using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Pulse.Utils;

public class TestContainerService(
    IConfiguration configuration,
    ILogger<TestContainerService> logger
) : IHostedService
{
    private readonly EventSourcingDbContainer
        _testContainer = EventSourcingDbContainer.FromConfiguration(configuration);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Starting test container");

        await _testContainer.Start(cancellationToken);
    }

    public async Task StopAsync(CancellationToken _) => await _testContainer.DisposeAsync();
}

