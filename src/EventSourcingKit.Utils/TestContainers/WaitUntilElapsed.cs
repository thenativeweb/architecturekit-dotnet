using System;
using System.Threading.Tasks;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace EventSourcingKit.Utils.TestContainers;

public class WaitUntilElapsed(TimeSpan delay) : IWaitUntil
{
    public async Task<bool> UntilAsync(IContainer container)
    {
        await Task.Delay(delay).ConfigureAwait(false);

        return true;
    }
}
