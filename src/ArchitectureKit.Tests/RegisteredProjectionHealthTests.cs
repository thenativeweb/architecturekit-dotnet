using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using ArchitectureKit.DependencyInjection;
using EventSourcingDb;
using EventSourcingDb.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// These tests check the health of the projections that are registered with the container, whose
// runs the application starts itself. Their names are known once they are registered, while their
// runs exist only once the application has started them.
public class RegisteredProjectionHealthTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string ReadyPath = "/health/ready";

    private const string AlivePath = "/health/alive";

    public static TheoryData<bool, string> EveryKind => new()
    {
        { true, "projection" },
        { true, "resumable" },
        { true, "transactional" },
        { false, "projection" },
        { false, "resumable" },
        { false, "transactional" },
    };

    // The endpoints are mapped before the application starts the runs, so that only reading the
    // runs with every request finds them.
    [Fact]
    public async Task JudgesTheProjectionsThatAreRegisteredWithTheContainer()
    {
        await using var application = await TestApplication.StartAsync(
            MapBoth,
            services =>
            {
                services.AddTransient<IClient>(_ => new UnreachableDatabase().CreateClient());
                services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
                services.AddProjection(Subjects.Exact("/books"), _ => Ignoring(), new ProjectionOptions { Name = "catalog" });
            });

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.False(body.GetProperty("isReady").GetBoolean());
        Assert.Equal(["catalog"], body.GetProperty("projections").EnumerateObject().Select(projection => projection.Name));

        (status, body) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("isAlive").GetBoolean());
    }

    [Fact]
    public async Task IsReadyOnceTheRegisteredProjectionsHaveCaughtUp()
    {
        var subject = UniqueNames.Subject("registered-projection-health");

        await using var application = await TestApplication.StartAsync(
            MapBoth,
            services =>
            {
                var configuration = Configuration(new()
                {
                    ["EventSourcingDb:BaseUrl"] = database.BaseUrl.ToString(),
                    ["EventSourcingDb:ApiToken"] = database.ApiToken,
                    ["ArchitectureKit:Source"] = Source,
                });
                services.AddEventSourcingDb(configuration);
                services.AddArchitectureKit(configuration);
                services.AddProjection(Subjects.Exact(subject), _ => Ignoring(), new ProjectionOptions { Name = "catalog" });
                services.AddProjection(Subjects.Exact(subject), _ => Ignoring(), new ProjectionOptions { Name = "loans" });
            });

        await Eventually.HoldsAsync(async () => (await AskAsync(application, ReadyPath)).Status == HttpStatusCode.OK);

        var (_, body) = await AskAsync(application, ReadyPath);
        Assert.True(body.GetProperty("isReady").GetBoolean());
        Assert.Equal("live", body.GetProperty("projections").GetProperty("catalog").GetProperty("phase").GetString());
        Assert.Equal("live", body.GetProperty("projections").GetProperty("loans").GetProperty("phase").GetString());
    }

    // Health reads the runs with every request, and finds none before the application has started
    // them, which it would take for an application that is ready. The application starts them
    // before its server takes the first request.
    [Fact]
    public async Task StartsTheProjectionsBeforeTheServerTakesRequests()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddTransient<IClient>(_ => new UnreachableDatabase().CreateClient());
        builder.Services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
        builder.Services.AddProjection(Subjects.Exact("/books"), _ => Ignoring(), new ProjectionOptions { Name = "catalog" });
        builder.Services.AddSingleton<RecordingServer>();
        builder.Services.AddSingleton<IServer>(services => services.GetRequiredService<RecordingServer>());
        await using var application = builder.Build();
        application.MapReadiness(ReadyPath);

        await application.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, application.Services.GetRequiredService<RecordingServer>().RunsWhenStarted);

        await application.StopAsync(TestContext.Current.CancellationToken);
    }

    // A host may start its server before the projections, such as a generic host whose services
    // are registered after ConfigureWebHostDefaults, so health may be asked before the runs exist.
    // Until then, the projections have not caught up for the first time, so the application is not
    // ready, but alive. The endpoints are asked without a server, since an application that is
    // started has started its runs.
    [Fact]
    public async Task IsNotReadyButAliveBeforeTheRegisteredProjectionsHaveBeenStarted()
    {
        var builder = WebApplication.CreateSlimBuilder();
        Register(builder.Services, "projection", "catalog");
        await using var application = builder.Build();
        MapBoth(application);

        var ready = await AskWithoutServerAsync(application, ReadyPath);
        Assert.Equal(503, ready.Status);
        Assert.Equal("{\"isReady\":false,\"projections\":{}}\n", ready.Body);

        var alive = await AskWithoutServerAsync(application, AlivePath);
        Assert.Equal(200, alive.Status);
        Assert.Equal("{\"isAlive\":true,\"projections\":{}}\n", alive.Body);
    }

    [Fact]
    public async Task IsReadyAndAliveWithoutAnyRegisteredProjection()
    {
        await using var application = await TestApplication.StartAsync(MapBoth);

        using var ready = await SendAsync(application, "GET", ReadyPath);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("{\"isReady\":true,\"projections\":{}}\n", await BodyOf(ready));

        using var alive = await SendAsync(application, "GET", AlivePath);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("{\"isAlive\":true,\"projections\":{}}\n", await BodyOf(alive));
    }

    // The store comes with runs that stay empty without any projection, which is no projection
    // that has not been started yet.
    [Fact]
    public async Task IsReadyAndAliveWithTheStoreButWithoutAnyRegisteredProjection()
    {
        await using var application = await TestApplication.StartAsync(
            MapBoth,
            services =>
            {
                services.AddTransient<IClient>(_ => new UnreachableDatabase().CreateClient());
                services.AddArchitectureKit(Configuration(new() { ["ArchitectureKit:Source"] = Source }));
            });

        using var ready = await SendAsync(application, "GET", ReadyPath);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("{\"isReady\":true,\"projections\":{}}\n", await BodyOf(ready));

        using var alive = await SendAsync(application, "GET", AlivePath);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("{\"isAlive\":true,\"projections\":{}}\n", await BodyOf(alive));
    }

    // The projections are not created before the application starts, so the names are checked
    // without a store.
    [Theory]
    [MemberData(nameof(EveryKind))]
    public async Task ThrowsForARegisteredProjectionWithoutAName(bool isReadiness, string kind)
    {
        var builder = WebApplication.CreateSlimBuilder();
        Register(builder.Services, "projection", "catalog");
        Register(builder.Services, kind, null);
        await using var application = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => Map(application, isReadiness));

        Assert.Equal("The projection 1 that is registered with the container has no name, give it one with ProjectionOptions.Name.", exception.Message);
    }

    [Theory]
    [MemberData(nameof(EveryKind))]
    public async Task ThrowsForTwoRegisteredProjectionsOfTheSameName(bool isReadiness, string kind)
    {
        var builder = WebApplication.CreateSlimBuilder();
        Register(builder.Services, "projection", "catalog");
        Register(builder.Services, "projection", "loans");
        Register(builder.Services, kind, "catalog");
        await using var application = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => Map(application, isReadiness));

        Assert.Equal("Two projections that are registered with the container are named 'catalog'.", exception.Message);
    }

    // The runs of the registered projections exist only once the application starts, so an
    // endpoint that kept a list of its own would watch none of them, and would answer that the
    // application is ready while its projections still catch up.
    [Theory]
    [InlineData(true, "MapReadiness")]
    [InlineData(false, "MapLiveness")]
    public async Task RefusesTheRunsOfTheRegisteredProjections(bool isReadiness, string method)
    {
        var builder = WebApplication.CreateSlimBuilder();
        Register(builder.Services, "projection", "catalog");
        await using var application = builder.Build();
        var runs = application.Services.GetRequiredService<ProjectionRuns>();

        var exception = Assert.Throws<ArgumentException>(() => isReadiness ? application.MapReadiness(ReadyPath, runs) : application.MapLiveness(AlivePath, runs));

        Assert.Equal("runs", exception.ParamName);
        Assert.StartsWith(
            $"The runs of the projections that are registered with the container are started only once the application starts, so the endpoint would watch none of them; use the overload of {method} without runs instead.",
            exception.Message,
            StringComparison.Ordinal);
    }

    private static void MapBoth(WebApplication application)
    {
        application.MapReadiness(ReadyPath);
        application.MapLiveness(AlivePath);
    }

    private static void Map(WebApplication application, bool isReadiness)
    {
        if (isReadiness)
        {
            application.MapReadiness(ReadyPath);
        }
        else
        {
            application.MapLiveness(AlivePath);
        }
    }

    // Registers a projection of the given kind, which is never created, since the application is
    // never started.
    private static void Register(IServiceCollection services, string kind, string? name)
    {
        var subjects = Subjects.Exact("/books");
        var options = new ProjectionOptions { Name = name };

        switch (kind)
        {
            case "projection":
                services.AddProjection(subjects, _ => throw new InvalidOperationException("The projection is never created."), options);
                break;
            case "resumable":
                services.AddResumableProjection(subjects, _ => throw new InvalidOperationException("The projection is never created."), options);
                break;
            case "transactional":
                services.AddTransactionalProjection(subjects, _ => throw new InvalidOperationException("The projection is never created."), options);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "The kind of projection is unknown.");
        }
    }

    private static IProjection Ignoring() => Projection.From((_, _) => Task.CompletedTask);

    private static IConfiguration Configuration(Dictionary<string, string?> settings) => new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    private static async Task<(HttpStatusCode Status, JsonElement Body)> AskAsync(WebApplication application, string path)
    {
        using var response = await SendAsync(application, "GET", path);
        using var body = JsonDocument.Parse(await BodyOf(response));

        return (response.StatusCode, body.RootElement.Clone());
    }

    // Asks an endpoint of an application with a request built without a server.
    private static async Task<Exchange> AskWithoutServerAsync(WebApplication application, string path)
    {
        var endpoint = ((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(candidate => candidate.RoutePattern.RawText == path);
        var requestDelegate = Assert.IsType<RequestDelegate>(endpoint.RequestDelegate);
        var exchange = new Exchange("GET", path);

        await requestDelegate(exchange.HttpContext);

        return exchange;
    }

    // A server that takes no requests, and records how many runs the application had started by
    // the time it started the server.
    private sealed class RecordingServer(ProjectionRuns runs) : IServer
    {
        public int RunsWhenStarted { get; private set; } = -1;

        public IFeatureCollection Features { get; } = new FeatureCollection();

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull
        {
            RunsWhenStarted = runs.Count;

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}
