using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;

namespace Pulse.Utils.TestContainers;

public interface ITestContainer : IAsyncDisposable
{
    public Task Start(CancellationToken cancellationToken);
    public Task Pause(CancellationToken cancellationToken);
    public Task Unpause(CancellationToken cancellationToken);
}

public abstract class TestContainer<TOptions>(
    IConfiguration configuration,
    string sectionName
) : ITestContainer
{
    protected IContainer Container = null!;
    protected ushort Port;

    protected readonly TOptions Options =
        configuration.GetSection(sectionName).Get<TOptions>()
        ?? throw new InvalidOperationException($"{sectionName} options are not configured.");

    protected readonly bool RandomizeHostPort = configuration.GetSection("RandomizeHostPort").Get<bool>();

    public async Task Start(CancellationToken cancellationToken) => await Container.StartAsync(cancellationToken);
    public async Task Pause(CancellationToken cancellationToken) => await Container.PauseAsync(cancellationToken);
    public async Task Unpause(CancellationToken cancellationToken) => await Container.UnpauseAsync(cancellationToken);

    public async ValueTask DisposeAsync() => await Container.DisposeAsync();
}
