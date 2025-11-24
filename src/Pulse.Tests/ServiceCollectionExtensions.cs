using System.Text.Json;
using System.Text.Json.Serialization;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.LibraryDomain.Events;
using Pulse.LibraryDomain.Projections;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Tests.Repositories;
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

            const ServiceLifetime lifetime = ServiceLifetime.Singleton;

            services.AddPulse(
                    configuration,
                    [typeof(BookCheckedOutEventV1).Assembly],
                    options => options.SubjectPrefix = testId
                )
                .WithDefaultCheckpointStore()
                .AddCollectionProjection<Book, Guid, InMemoryCollectionProjectionRepository<Book, Guid>>(lifetime)
                .AddCollectionProjection<UserBookHistory, Guid, InMemoryCollectionProjectionRepository<UserBookHistory, Guid>>(lifetime)
                .AddInstanceProjection<LibraryStats, InMemoryInstanceProjectionRepository<LibraryStats>>(lifetime);
        }
}
