using EventSourcingDb.DependencyInjection;
using Pulse;
using Pulse.Examples.RestMediatrPostgres.Api;
using Pulse.Examples.RestMediatrPostgres.Domain;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using Pulse.Examples.RestMediatrPostgres.Infrastructure;
using Pulse.Examples.RestMediatrPostgres.Shared;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Publishing;
using Pulse.Utils.TestContainers;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITestContainer>(new EventSourcingDbContainer(builder.Configuration));
    builder.Services.AddSingleton<ITestContainer>(new PostgreSqlContainer(builder.Configuration));
    builder.Services.AddHostedService<TestContainerService>();
    builder.Services.AddHostedService<DbInitializationService>();
}

var assembly = typeof(Pulse.Examples.RestMediatrPostgres.Program).Assembly;

builder.Services.AddEventSourcingDb(builder.Configuration);
builder.Services.AddPulse(
        builder.Configuration,
        [assembly]
    )
    .AddCheckpointStore<PostgresCheckpointStore>()
    .AddEventPublisher<MediatorEventPublisher>()
    .AddProjection<Book, Guid, ProjectionRepository<Book, Guid>, IProjectionRepository<Book, Guid>>();

builder.Services.AddPresentation();
builder.Services.AddApplication(assembly);
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.MapControllers();

app.Run();

// Not needed from .NET 10 onwards, but we target .NET 9 as well
namespace Pulse.Examples.RestMediatrPostgres
{
    public partial class Program;
}
