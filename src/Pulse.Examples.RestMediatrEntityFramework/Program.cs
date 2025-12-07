using EventSourcingDb.DependencyInjection;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pulse;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Examples.RestMediatrEntityFramework.Shared;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Publishing;
using Pulse.Utils;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<TestContainerService>();
}

builder.Services.AddControllers();

builder.Services.AddEventSourcingDb(builder.Configuration);

var assembly = typeof(Program).Assembly;

builder.Services.AddPulse(
        builder.Configuration,
        [assembly]
    )
    .WithDefaultCheckpointStore()
    .AddEventPublisher<MediatorEventPublisher>()
    .AddCollectionProjection<Book, Guid, CollectionProjectionRepository<Book, Guid>,
        ICollectionProjectionRepository<Book, Guid>>();

builder.Services.AddDbContext<ExampleDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection"))
);

builder.Services.AddMediatR(c => c.RegisterServicesFromAssembly(assembly));
builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));

var app = builder.Build();

app.MapControllers();

using var scope = app.Services.CreateScope();
var db = scope.ServiceProvider.GetRequiredService<ExampleDbContext>();
db.Database.EnsureDeleted();
db.Database.EnsureCreated();

app.Run();

// Not needed from .NET 10 onwards, but we target .NET 9 as well
public partial class Program;

