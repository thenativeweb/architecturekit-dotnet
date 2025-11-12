using EventSourcingDb.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Pulse;
using Pulse.Examples.RestMediatrEntityFramework.Application.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Utils;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();

builder.Services.AddEventSourcingDb(builder.Configuration);

builder.Services.AddPulse(
    builder.Configuration,
    [typeof(Program).Assembly]
  )
  .WithDefaultCheckpointStore()
  .AddCollectionProjection<Book, Guid, BookRepository>();

builder.Services.AddDbContext<ExampleDbContext>(options =>
  options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection"))
);

builder.Services.AddMediatR(c =>
  {
    c.RegisterServicesFromAssembly(typeof(Program).Assembly);
  }
);

if (builder.Environment.IsDevelopment())
{
  builder.Services.AddHostedService<TestContainerService>();
}

var app = builder.Build();

app.MapControllers();

app.Run();
