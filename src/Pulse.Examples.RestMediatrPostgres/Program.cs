using EventSourcingDb.DependencyInjection;
using MediatR;
using Pulse;
using Pulse.Examples.RestMediatrPostgres.Application.Books.Projections;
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

builder.Services.AddControllers();

builder.Services.AddEventSourcingDb(builder.Configuration);

var assembly = typeof(Pulse.Examples.RestMediatrPostgres.Program).Assembly;

builder.Services.AddPulse(
        builder.Configuration,
        [assembly]
    )
    .WithDefaultCheckpointStore()
    .AddEventPublisher<MediatorEventPublisher>()
    .AddCollectionProjection<Book, Guid, CollectionProjectionRepository<Book, Guid>,
        ICollectionProjectionRepository<Book, Guid>>();

builder.Services.AddPostgreSql(builder.Configuration);

builder.Services.AddMediatR(c => c.RegisterServicesFromAssembly(assembly));
builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));

var app = builder.Build();

app.MapControllers();

app.Run();

// Not needed from .NET 10 onwards, but we target .NET 9 as well
namespace Pulse.Examples.RestMediatrPostgres
{
    public partial class Program;
}
