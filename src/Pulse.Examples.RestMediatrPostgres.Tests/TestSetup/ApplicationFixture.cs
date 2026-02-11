using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;
using Pulse.Examples.RestMediatrPostgres.Domain;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Utils.TestContainers;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrPostgres.Tests.TestSetup;

public class ApplicationFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(Pulse.Examples.RestMediatrPostgres.Program).Assembly;

        var eventSourcingDbContainer = new EventSourcingDbContainer(configuration);
        eventSourcingDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddApplication(assembly);
        services.AddEventSourcingDb(configuration, eventSourcingDbContainer.ConfigureOptions);
        services.AddPulse(
                configuration,
                [assembly]
            )
            .WithDefaultCheckpointStore()
            .AddProjection<Book, Guid, InMemoryProjectionRepository<Book, Guid>,
                IProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.Tests.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
