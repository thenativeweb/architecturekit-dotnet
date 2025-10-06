using System.Text.Json;
using System.Text.Json.Serialization;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
      .AddIdentifiedProjection<Book, uint>()
      .AddIdentifiedProjection<UserBookHistory, Guid>()
      .AddInstanceProjection<LibraryStats>();

    services.AddSingleton<InMemoryIdProjectionRepository<Book, uint>>();
    services.AddSingleton<IIdProjectionDataStore<Book, uint>>(sp =>
      sp.GetRequiredService<InMemoryIdProjectionRepository<Book, uint>>()
    );

    services.AddSingleton<InMemoryIdProjectionRepository<UserBookHistory, Guid>>();
    services.AddSingleton<IIdProjectionDataStore<UserBookHistory, Guid>>(sp =>
      sp.GetRequiredService<InMemoryIdProjectionRepository<UserBookHistory, Guid>>()
    );

    services.AddSingleton<InMemoryInstanceProjectionRepository<LibraryStats>>();
    services.AddSingleton<IInstanceProjectionDataStore<LibraryStats>>(sp =>
      sp.GetRequiredService<InMemoryInstanceProjectionRepository<LibraryStats>>()
    );
  }
}
