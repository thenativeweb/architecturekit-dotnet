using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class DbFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    protected override void AddServices(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        var mongoDbContainer = new MongoDbContainer(configuration);

        mongoDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddInfrastructure(configuration, mongoDbContainer.ConfigureOptions);
        services.AddScoped<IProjectionDataStore<Book, Guid>, ProjectionRepository<Book, Guid>>();
        services.AddScoped<IProjectionRepository<Book, Guid>, ProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.Tests.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
