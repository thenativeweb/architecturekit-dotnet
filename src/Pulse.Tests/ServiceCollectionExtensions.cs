using System.Text.Json;
using System.Text.Json.Serialization;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestDomain.Projections;
using Pulse.Tests.TestDomain.Projections.Search;
using Pulse.Tests.TestDomain.Projections.Stats;
using Pulse.Tests.TestDomain.Projections.UserBookHistory;
using Pulse.Tests.TestDomain.Projectors;
using Pulse.Utils.TestContainers;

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

        const ServiceLifetime lifetime = ServiceLifetime.Singleton;

        services.AddPulse(
                configuration,
                [typeof(BookCheckedOutEventV1).Assembly],
                options => options.SubjectPrefix = testId
            )
            .WithDefaultCheckpointStore()
            .AddProjector<CustomProjector>(lifetime)
            .AddProjection<Book, Guid, InMemoryProjectionRepository<Book, Guid>,
                IProjectionRepository<Book, Guid>>(lifetime)
            .AddProjection<UserBookHistory, Guid,
                InMemoryProjectionRepository<UserBookHistory, Guid>,
                IProjectionRepository<UserBookHistory, Guid>>(lifetime)
            .AddProjection<LibraryStats, string,
                InMemoryProjectionRepository<LibraryStats, string>,
                IProjectionRepository<LibraryStats, string>>(lifetime);
    }
}
