using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Observing;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;
using Xunit.Sdk;

namespace Pulse.Tests.TestSetup;

public class Fixture : TestBedFixture, IAsyncLifetime
{
        private readonly EventSourcingDbContainer _testContainer;
        private IEventStoreObserver? _observer;
        private readonly string _testId = Guid.NewGuid().ToString();
        private readonly CancellationTokenSource _cancellationTokenSource = new();

        public Fixture(IMessageSink _)
        {
            _testContainer = EventSourcingDbContainer.FromConfiguration(Configuration!);
        }

        public async ValueTask InitializeAsync() => await _testContainer.Start();

        public async Task StartObserver(ITestOutputHelper testOutputHelper)
        {
            _observer = Get<IEventStoreObserver>(testOutputHelper);
            await _observer.Start(_cancellationTokenSource.Token);
        }

        public Task WaitForProjections() => Task.Delay(20);

        public T Get<T>(ITestOutputHelper testOutputHelper)
            => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

        protected override void AddServices(
            IServiceCollection services,
            IConfiguration? configuration
        )
        {
            if (configuration is null)
            {
                throw new Exception("Configuration is null.");
            }

            services.AddServices(configuration, _testContainer, _testId);
        }

        protected override IEnumerable<TestAppSettings> GetTestAppSettings()
        {
            yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
        }

        protected override async ValueTask DisposeAsyncCore()
        {
            await _testContainer.DisposeAsync();

            if (_observer is not null)
            {
                await _cancellationTokenSource.CancelAsync();
            }
        }
}
