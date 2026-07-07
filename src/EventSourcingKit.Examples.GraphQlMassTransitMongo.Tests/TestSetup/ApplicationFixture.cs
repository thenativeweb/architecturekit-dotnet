using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EventSourcingDb.DependencyInjection;
using EventSourcingKit.Defaults;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils;
using EventSourcingKit.Utils.TestContainers;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class ApplicationFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    private ITestHarness? _harness;

    public async Task<ITestHarness> StartTestHarness(ITestOutputHelper testOutputHelper)
    {
        if (_harness is not null)
        {
            return _harness;
        }

        var provider = GetServiceProvider(testOutputHelper);

        _harness = await provider.StartTestHarness();

        return _harness;
    }

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(global::EventSourcingKit.Examples.GraphQlMassTransitMongo.Program).Assembly;

        var eventSourcingDbContainer = new EventSourcingDbContainer(configuration);
        eventSourcingDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddMassTransitTestHarness(c => { c.AddPresentation(); });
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

    protected override async ValueTask DisposeAsyncCore()
    {
        // MassTransit needs async disposal
        var serviceProvider = GetServiceProvider(new NoopTestOutputHelper());
        await serviceProvider.DisposeAsync();
    }
}
