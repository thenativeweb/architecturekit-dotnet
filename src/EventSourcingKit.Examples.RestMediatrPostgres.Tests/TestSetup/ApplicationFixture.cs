using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EventSourcingDb.DependencyInjection;
using EventSourcingKit.Defaults;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;

public class ApplicationFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(Program).Assembly;

        var eventSourcingDbContainer = new EventSourcingDbContainer(configuration);
        eventSourcingDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddApplication(assembly);
        services.AddEventSourcingDb(configuration, eventSourcingDbContainer.ConfigureOptions);
        services.AddEventSourcingKit(
                configuration,
                [assembly]
            )
            .AddProjection<Book, Guid, InMemoryProjectionRepository<Book, Guid>,
                IProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.Tests.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
