using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Projecting;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;
using Xunit.Sdk;
using Xunit.v3;

namespace Pulse.Examples.RestMediatrEntityFramework.Tests.TestSetup;

public class DbFixture(
    IMessageSink messageSink
) : TestBedFixture, IAsyncLifetime
{
    private readonly Guid _testId = Guid.NewGuid();

    private string TestDatabaseName => $"test{_testId:N}.db";

    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    public ValueTask InitializeAsync()
    {
        messageSink.OnMessage(new DiagnosticMessage("Initializing DbFixture"));

        return ValueTask.CompletedTask;
    }

    protected override void AddServices(IServiceCollection services, IConfiguration? configuration)
    {
        services.AddDbContext<ExampleDbContext>(options =>
            options.UseSqlite($"DataSource={TestDatabaseName}")
        );
        services.AddScoped<ICollectionProjectionDataStore<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
        services.AddScoped<ICollectionProjectionRepository<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings() => [];

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}

