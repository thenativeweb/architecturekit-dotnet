using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;

public class DbFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    private PostgreSqlContainer? _postgreSqlContainer;


    protected override void AddServices(
        IServiceCollection services,
        IConfiguration configuration
    )
    {
        _postgreSqlContainer = new PostgreSqlContainer(configuration);
        _postgreSqlContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddInfrastructure(configuration, _postgreSqlContainer.ConfigureOptions);
        services.AddScoped<IProjectionDataStore<Book, Guid>, ProjectionRepository<Book, Guid>>();
        services.AddScoped<IProjectionRepository<Book, Guid>, ProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.Tests.json", IsOptional = false };
    }

    protected override ValueTask DisposeAsyncCore() => ValueTask.CompletedTask;
}
