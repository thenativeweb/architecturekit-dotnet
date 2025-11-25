using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pulse.Observing;
using Xunit;
using Xunit.Abstractions;

namespace Pulse.Tests.TestSetup;

public class Fixture : IAsyncLifetime
{
    private readonly EventSourcingDbContainer _testContainer;
    private IEventStoreObserver? _observer;
    private readonly string _testId = Guid.NewGuid().ToString();
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private ServiceProvider? _serviceProvider;
    private IConfiguration? _configuration;

    public Fixture()
    {
        var configurationBuilder = new ConfigurationBuilder();
        configurationBuilder.AddJsonFile("appsettings.json", optional: false);
        _configuration = configurationBuilder.Build();

        _testContainer = EventSourcingDbContainer.FromConfiguration(_configuration);
    }

    public async Task InitializeAsync()
    {
        await _testContainer.Start();

        var services = new ServiceCollection();
        services.AddServices(_configuration!, _testContainer, _testId);
        _serviceProvider = services.BuildServiceProvider();
    }

    public async Task StartObserver(ITestOutputHelper testOutputHelper)
    {
        _observer = Get<IEventStoreObserver>(testOutputHelper);
        await _observer.Start(_cancellationTokenSource.Token);
    }

    public Task WaitForProjections() => Task.Delay(20);

    public T Get<T>(ITestOutputHelper testOutputHelper)
    {
        if (_serviceProvider is null)
        {
            throw new Exception("Service provider not initialized.");
        }

        var service = _serviceProvider.GetService<T>();
        if (service is null)
        {
            throw new Exception($"Service missing: {typeof(T).Name}.");
        }

        return service;
    }

    public async Task DisposeAsync()
    {
        await _testContainer.DisposeAsync();

        if (_observer is not null)
        {
            await _cancellationTokenSource.CancelAsync();
        }

        _serviceProvider?.Dispose();
    }
}
