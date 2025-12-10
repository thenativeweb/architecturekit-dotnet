using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Pulse.Utils.TestContainers;

public class WaitUntilSecondsElapsed : IWaitUntil
{
    public async Task<bool> UntilAsync(IContainer container)
    {
        await Task.Delay(1000);

        return true;
    }
}
