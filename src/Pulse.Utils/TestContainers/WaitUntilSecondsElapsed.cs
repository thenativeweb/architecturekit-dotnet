using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Pulse.Utils.TestContainers;

public class WaitUntilSecondsElapsed(int seconds = 1000) : IWaitUntil
{
    public async Task<bool> UntilAsync(IContainer container)
    {
        await Task.Delay(seconds);

        return true;
    }
}
