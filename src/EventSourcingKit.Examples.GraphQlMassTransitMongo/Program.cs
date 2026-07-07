using System;
using EventSourcingDb.DependencyInjection;
using EventSourcingKit;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Api;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITestContainer>(new EventSourcingDbContainer(builder.Configuration));
    builder.Services.AddSingleton<ITestContainer>(new MongoDbContainer(builder.Configuration));
    builder.Services.AddHostedService<TestContainerService>();
}

builder.Services.AddEventSourcingDb(builder.Configuration);

var assembly = typeof(EventSourcingKit.Examples.GraphQlMassTransitMongo.Program).Assembly;

builder.Services.AddEventSourcingKit(
        builder.Configuration,
        [assembly]
    )
    .AddProjection<Book, Guid, ProjectionRepository<Book, Guid>, IProjectionRepository<Book, Guid>>();

builder.Services.AddPresentation(builder.Environment);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.MapGraphQL();

app.RunWithGraphQLCommands(args);

// Exposes Program as a public, referenceable type: used as the assembly marker above and by WebApplicationFactory in the tests.
namespace EventSourcingKit.Examples.GraphQlMassTransitMongo
{
    public partial class Program;
}
