using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Observing;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Tests.TestSetup;

public class Fixture : TestBedFixture
{
    private EventSourcingDbContainer? _testContainer;
    private IEventStoreObserver? _observer;
    private readonly string _testId = Guid.NewGuid().ToString();
    private readonly CancellationTokenSource _cancellationTokenSource = new();

    public async Task StartObserver(ITestOutputHelper testOutputHelper)
    {
        _observer = Get<IEventStoreObserver>(testOutputHelper);
        await _observer.Start(_cancellationTokenSource.Token);
    }

    public async Task WaitForProjections(uint expectedEventId, ITestOutputHelper testOutputHelper)
    {
        var checkpointStore = Get<ICheckpointStore>(testOutputHelper);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        while (true)
        {
            var checkpoint = await checkpointStore.GetLastCheckpoint(cts.Token);
            if (checkpoint.EventId >= expectedEventId)
            {
                return;
            }

            await Task.Delay(50, cts.Token);
        }
    }

    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    protected override void AddServices(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        _testContainer = new EventSourcingDbContainer(configuration);
        _testContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddServices(configuration, _testContainer, new Subject("/" + _testId));
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    public async Task PauseEventSourcingDbContainer(CancellationToken cancellationToken)
    {
        if (_testContainer is not null)
        {
            await _testContainer.Pause(cancellationToken);
        }
    }

    public async Task UnpauseEventSourcingDbContainer(CancellationToken cancellationToken)
    {
        if (_testContainer is not null)
        {
            await _testContainer.Unpause(cancellationToken);
        }
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        if (_testContainer is not null)
        {
            await _testContainer.DisposeAsync();
        }

        if (_observer is not null)
        {
            await _cancellationTokenSource.CancelAsync();
        }
    }
}
