using EventSourcingDb.DependencyInjection;
using MassTransit;
using MassTransit.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.CommandHandlers;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Utils;
using Pulse.Utils.TestContainers;
using Xunit;
using Xunit.Microsoft.DependencyInjection;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;

public class ApplicationFixture : TestBedFixture
{
    public T Get<T>(ITestOutputHelper testOutputHelper)
        => GetService<T>(testOutputHelper) ?? throw new Exception($"Service missing: {typeof(T).Name}.");

    private ITestHarness? _harness;

    public async Task<ITestHarness> StartTestHarness(ITestOutputHelper testOutputHelper)
    {
        if (_harness is not null)
        {
            return _harness;
        }

        var provider = GetServiceProvider(testOutputHelper);

        _harness = await provider.StartTestHarness();

        return _harness;
    }

    protected override void AddServices(IServiceCollection services, IConfiguration configuration)
    {
        var assembly = typeof(Pulse.Examples.GraphQlMassTransitMongo.Program).Assembly;

        var eventSourcingDbContainer = new EventSourcingDbContainer(configuration);
        eventSourcingDbContainer.Start(TestContext.Current.CancellationToken).GetAwaiter().GetResult();

        services.AddMassTransitTestHarness(x =>
            {
                x.AddConsumer<RegisterBookCommandHandler>();
                x.AddRequestClient<RegisterBookCommand>();

                x.AddDelayedMessageScheduler();

                x.UsingInMemory((context, cfg) =>
                    {
                        cfg.UseDelayedMessageScheduler();

                        cfg.ConfigureEndpoints(context);
                    }
                );
            }
        );
        services.AddEventSourcingDb(configuration, eventSourcingDbContainer.ConfigureOptions);
        services.AddPulse(
                configuration,
                [assembly]
            )
            .WithDefaultCheckpointStore()
            .AddCollectionProjection<Book, Guid, InMemoryCollectionProjectionProjectionRepository<Book, Guid>,
                ICollectionProjectionRepository<Book, Guid>>();
    }

    protected override IEnumerable<TestAppSettings> GetTestAppSettings()
    {
        yield return new TestAppSettings { Filename = "appsettings.json", IsOptional = false };
    }

    protected override async ValueTask DisposeAsyncCore()
    {
        // MassTransit needs async disposal
        var sp = GetServiceProvider(new NoopTestOutputHelper());
        await sp.DisposeAsync();
    }
}
