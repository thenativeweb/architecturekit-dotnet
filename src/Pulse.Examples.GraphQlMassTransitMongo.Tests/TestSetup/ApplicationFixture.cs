using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo.Application;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Utils.TestContainers;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class ApplicationFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(Pulse.Examples.GraphQlMassTransitMongo.Program).Assembly;

        var eventSourcingDbContainer = new EventSourcingDbContainer(configuration);
        eventSourcingDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddApplication();
        services.AddEventSourcingDb(configuration, eventSourcingDbContainer.ConfigureOptions);
        services.AddPulse(
                configuration,
                [assembly]
            )
            .WithDefaultCheckpointStore()
            .AddCollectionProjection<Book, Guid, InMemoryCollectionProjectionProjectionRepository<Book, Guid>,
                ICollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
