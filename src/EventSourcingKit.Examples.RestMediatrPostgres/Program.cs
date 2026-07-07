using System;
using EventSourcingDb.DependencyInjection;
using EventSourcingKit;
using EventSourcingKit.Examples.RestMediatrPostgres.Api;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;
using EventSourcingKit.Observing;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITestContainer>(new EventSourcingDbContainer(builder.Configuration));
    builder.Services.AddSingleton<ITestContainer>(new PostgreSqlContainer(builder.Configuration));
    builder.Services.AddHostedService<TestContainerService>();
    builder.Services.AddHostedService<DbInitializationService>();
}

var assembly = typeof(EventSourcingKit.Examples.RestMediatrPostgres.Program).Assembly;

builder.Services.AddEventSourcingDb(builder.Configuration);
builder.Services.AddEventSourcingKit(
        builder.Configuration,
        [assembly]
    )
    .AddCheckpointStore<PostgresCheckpointStore>()
    .AddProjection<Book, Guid, ProjectionRepository<Book, Guid>, IProjectionRepository<Book, Guid>>();

builder.Services.AddPresentation();
builder.Services.AddApplication(assembly);
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.MapControllers();

app.Run();

// Exposes Program as a public, referenceable type: used as the assembly marker above and by WebApplicationFactory in the tests.
namespace EventSourcingKit.Examples.RestMediatrPostgres
{
    public partial class Program;
}
