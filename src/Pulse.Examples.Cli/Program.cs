using ConsoleAppFramework;
using EventSourcingDb.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse;
using Pulse.Examples.Cli.Commands;
using Pulse.Examples.Cli.Events;

var app = ConsoleApp.Create()
    .ConfigureServices(services =>
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddEnvironmentVariables()
            .Build();

        services.AddEventSourcingDb(configuration);
        services.AddPulse(
            configuration,
            [typeof(BookRegisteredEventV1).Assembly]
        );
    });

app.Add<GenerateTestDataCommand>();

await app.RunAsync(args);
