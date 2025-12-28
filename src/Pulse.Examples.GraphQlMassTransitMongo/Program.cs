using EventSourcingDb.DependencyInjection;
using Pulse;
using Pulse.Examples.GraphQlMassTransitMongo.Application;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;
using Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;
using Pulse.Examples.GraphQlMassTransitMongo.Presentation;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Publishing;
using Pulse.Utils.TestContainers;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITestContainer>(new EventSourcingDbContainer(builder.Configuration));
    builder.Services.AddSingleton<ITestContainer>(new MongoDbContainer(builder.Configuration));
    builder.Services.AddHostedService<TestContainerService>();
}

builder.Services.AddEventSourcingDb(builder.Configuration);

var assembly = typeof(Pulse.Examples.GraphQlMassTransitMongo.Program).Assembly;

builder.Services.AddPulse(
        builder.Configuration,
        [assembly]
    )
    .WithDefaultCheckpointStore()
    .AddEventPublisher<MassTransitEventPublisher>()
    .AddCollectionProjection<Book, Guid, CollectionProjectionRepository<Book, Guid>,
        ICollectionProjectionRepository<Book, Guid>>();

builder.Services.AddPresentation(builder.Environment);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.MapGraphQL();

app.RunWithGraphQLCommands(args);

// Not needed from .NET 10 onwards, but we target .NET 9 as well
namespace Pulse.Examples.GraphQlMassTransitMongo
{
    public partial class Program;
}
