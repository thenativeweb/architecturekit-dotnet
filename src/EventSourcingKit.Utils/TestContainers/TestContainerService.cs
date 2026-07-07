using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EventSourcingKit.Utils.TestContainers;

public class TestContainerService(
    IEnumerable<ITestContainer> testContainers,
    ILogger<TestContainerService> logger
) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Starting test containers");

        foreach (var testContainer in testContainers)
        {
            await testContainer.Start(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task StopAsync(CancellationToken _)
    {
        foreach (var testContainer in testContainers)
        {
            await testContainer.DisposeAsync().ConfigureAwait(false);
        }
    }
}
