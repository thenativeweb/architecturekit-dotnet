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
using Xunit.Sdk;
using Xunit.v3;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class DbFixture(
    IMessageSink messageSink
) : TestBedFixture, IAsyncLifetime
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    private MongoDbContainer? _mongoDbContainer;

    public async ValueTask InitializeAsync()
    {
        messageSink.OnMessage(new DiagnosticMessage("Initializing DbFixture"));
        _mongoDbContainer = new MongoDbContainer(Configuration!);

        await _mongoDbContainer.Start(TestContext.Current.CancellationToken);
    }

    protected override void AddServices(IServiceCollection services, IConfiguration? configuration)
    {
        services.AddInfrastructure(configuration!, _mongoDbContainer!.ConfigureOptions);
        services.AddScoped<ICollectionProjectionDataStore<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
        services.AddScoped<ICollectionProjectionRepository<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        if (_mongoDbContainer is not null)
        {
            await _mongoDbContainer.DisposeAsync();
        }
    }
}
