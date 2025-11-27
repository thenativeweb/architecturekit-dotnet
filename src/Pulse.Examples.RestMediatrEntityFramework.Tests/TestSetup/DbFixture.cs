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

public class DbFixture : TestBedFixture, IAsyncLifetime
{
  private readonly IMessageSink _messageSink;

  public DbFixture(IMessageSink messageSink)
  {
    _messageSink = messageSink;
  }

  public T Get<T>(ITestOutputHelper testOutputHelper)
    => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

  public ValueTask InitializeAsync()
  {
    _messageSink.OnMessage(new DiagnosticMessage("Initializing DbFixture"));

    if (File.Exists("database.db"))
    {
      File.Delete("database.db");
    }

    return ValueTask.CompletedTask;
  }

  protected override void AddServices(IServiceCollection services, IConfiguration? configuration)
  {
    services.AddDbContext<ExampleDbContext>(options =>
      options.UseSqlite("DataSource=database.db")
    );
    services.AddScoped<ICollectionProjectionDataStore<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
    services.AddScoped<ICollectionProjectionRepository<Book, Guid>, CollectionProjectionRepository<Book, Guid>>();
  }

  protected override IEnumerable<TestAppSettings> GetTestAppSettings()
  {
    return [];
  }

  protected override async ValueTask DisposeAsyncCore()
  {
  }
}
