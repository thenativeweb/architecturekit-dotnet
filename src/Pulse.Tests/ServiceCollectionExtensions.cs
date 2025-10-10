using System.Text.Json;
using System.Text.Json.Serialization;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Tests.Repositories;
using Pulse.Tests.TestDomain.Projections;
using Pulse.Tests.TestSetup;

namespace Pulse.Tests;

public static class ServiceCollectionExtensions
{
  public static void AddServices(
    this IServiceCollection services,
    IConfiguration configuration,
    EventSourcingDbContainer testContainer,
    string testId
  )
  {
    var serializerOptions = new JsonSerializerOptions(JsonSerializerOptions.Web)
    {
      Converters = { new JsonStringEnumConverter() }
    };

    services.AddEventSourcingDb(
      configuration,
      testContainer.ConfigureOptions,
      serializerOptions
    );
    services.AddPulse(
        configuration,
        options => options.SubjectPrefix = testId
      )
      .WithDefaultCheckpointStore()
      .AddCollectionProjection<Book, uint>()
      .AddCollectionProjection<UserBookHistory, Guid>()
      .AddInstanceProjection<LibraryStats>();

    services.AddSingleton<InMemoryCollectionProjectionRepository<Book, uint>>();
    services.AddSingleton<ICollectionProjectionDataStore<Book, uint>>(sp =>
      sp.GetRequiredService<InMemoryCollectionProjectionRepository<Book, uint>>()
    );

    services.AddSingleton<InMemoryCollectionProjectionRepository<UserBookHistory, Guid>>();
    services.AddSingleton<ICollectionProjectionDataStore<UserBookHistory, Guid>>(sp =>
      sp.GetRequiredService<InMemoryCollectionProjectionRepository<UserBookHistory, Guid>>()
    );

    services.AddSingleton<InMemoryInstanceProjectionRepository<LibraryStats>>();
    services.AddSingleton<IInstanceProjectionDataStore<LibraryStats>>(sp =>
      sp.GetRequiredService<InMemoryInstanceProjectionRepository<LibraryStats>>()
    );
  }
}
