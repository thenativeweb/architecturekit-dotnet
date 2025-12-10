using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Examples.RestMediatrPostgres.Application.Books.Projections;
using Pulse.Examples.RestMediatrPostgres.Infrastructure;
using Pulse.Projecting;
using Pulse.Utils.TestContainers;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;
using Xunit.Sdk;
using Xunit.v3;

namespace Pulse.Examples.RestMediatrPostgres.Tests.TestSetup;

public class DbFixture(
    IMessageSink messageSink
) : TestBedFixture, IAsyncLifetime
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    private PostgreSqlContainer? _postgreSqlContainer;

    public async ValueTask InitializeAsync()
    {
        messageSink.OnMessage(new DiagnosticMessage("Initializing DbFixture"));
        _postgreSqlContainer = new PostgreSqlContainer(Configuration!);

        await _postgreSqlContainer.Start(TestContext.Current.CancellationToken);
    }

    protected override void AddServices(IServiceCollection services, IConfiguration? configuration)
    {
        services.AddInfrastructure(configuration!, _postgreSqlContainer!.ConfigureOptions);
        services.AddScoped<ICollectionProjectionDataStore<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
        services.AddScoped<ICollectionProjectionRepository<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        if (_postgreSqlContainer is not null)
        {
            await _postgreSqlContainer.DisposeAsync();
        }
    }
}
