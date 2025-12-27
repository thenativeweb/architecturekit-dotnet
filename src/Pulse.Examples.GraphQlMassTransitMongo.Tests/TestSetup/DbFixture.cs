using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;
using Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;
using Pulse.Projecting;
using Pulse.Utils.TestContainers;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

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
        services.AddScoped<ICollectionProjectionDataStore<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
        services.AddScoped<ICollectionProjectionRepository<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
