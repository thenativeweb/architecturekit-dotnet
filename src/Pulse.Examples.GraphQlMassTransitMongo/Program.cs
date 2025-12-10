using EventSourcingDb.DependencyInjection;
using MassTransit;
using Pulse;
using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.CommandHandlers;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Shared;
using Pulse.Observing;
using Pulse.Utils.TestContainers;

var builder = WebApplication.CreateBuilder(args);


var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<ITestContainer>(new EventSourcingDbContainer(builder.Configuration));
    builder.Services.AddHostedService<TestContainerService>();
}

builder.Services.AddEventSourcingDb(builder.Configuration);

var assembly = typeof(Pulse.Examples.GraphQlMassTransitMongo.Program).Assembly;

builder.Services.AddPulse(
        builder.Configuration,
        [assembly]
    )
    .WithDefaultCheckpointStore();


builder.Services.AddMediator(cfg =>
{
    cfg.AddConsumer<RegisterBookCommandHandler>();
});

builder.Services.AddMassTransit(x =>
{
    x.AddConsumer<RegisterBookCommandHandler>();
    x.AddRequestClient<RegisterBookCommandHandler>();

    x.UsingInMemory((context, cfg) =>
    {
        cfg.UseConsumeFilter(typeof(LoggerFilter<>), context);
    });
});

app.Run();

// Not needed from .NET 10 onwards, but we target .NET 9 as well
namespace Pulse.Examples.GraphQlMassTransitMongo
{
    public partial class Program;
}
