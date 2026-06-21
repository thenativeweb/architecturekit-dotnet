using System.Text.Json;
using System.Text.Json.Serialization;
using EventSourcingDb.DependencyInjection;
using EventSourcingKit.Defaults;
using EventSourcingKit.Projecting;
using EventSourcingKit.Tests.TestDomain;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestDomain.Projections.Search;
using EventSourcingKit.Tests.TestDomain.Projections.Stats;
using EventSourcingKit.Tests.TestDomain.Projections.UserBookHistory;
using EventSourcingKit.Tests.TestDomain.Projectors;
using EventSourcingKit.Tests.TestSetup;
using EventSourcingKit.Tests.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventSourcingKit.Tests;

public static class ServiceCollectionExtensions
{
    public static void AddServices(
        this IServiceCollection services,
        IConfiguration configuration,
        EventSourcingDbContainer testContainer,
        Subject testId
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
        ).AddHttpMessageHandler(() => new RetryOnceAfterDelegatingHandler(2000))
        .ConfigureHttpClient(client => client.Timeout = TimeSpan.FromSeconds(3));

        const ServiceLifetime lifetime = ServiceLifetime.Singleton;

        services.AddEventSourcingKit(
                configuration,
                [typeof(BookCheckedOutEventV1).Assembly],
                options => options.SubjectPrefix = testId
            )
            .AddProjector<CustomProjector>(lifetime)
            .AddProjection<Book, Guid, InMemoryProjectionRepository<Book, Guid>,
                IProjectionRepository<Book, Guid>>(lifetime)
            .AddProjection<UserBookHistory, Guid,
                InMemoryProjectionRepository<UserBookHistory, Guid>,
                IProjectionRepository<UserBookHistory, Guid>>(lifetime)
            .AddProjection<LibraryStats, string,
                InMemoryProjectionRepository<LibraryStats, string>,
                IProjectionRepository<LibraryStats, string>>(lifetime);

        services.AddTransient<WeekendAndHolidayCalendarService>();
    }
}
