using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static ArchitectureKit.Tests.TestRequests;

namespace ArchitectureKit.Tests;

// These tests check the health of the runs that an application hands over itself. They put the runs
// into their phases by hand, rather than running projections against a database, since how a run
// gets into a phase is part of the tests of the projections. The applications here have no
// function that determines a user, since health asks for none.
public class HealthTests
{
    private const string ReadyPath = "/health/ready";

    private const string AlivePath = "/health/alive";

    // The phase begins at a moment with a fraction of a second, so that the answer shows how
    // precisely it is written.
    private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero).AddTicks(1234567);

    private readonly FakeTimeProvider _time = new(Start);

    public static TheoryData<string, Phase, bool, bool, bool> Verdicts => new()
    {
        { "catching up for the first time", Phase.CatchingUp, false, false, true },
        { "reconnecting before it has ever caught up", Phase.Reconnecting, false, false, true },
        { "live", Phase.Live, true, true, true },
        { "reconnecting after it has caught up", Phase.Reconnecting, true, true, true },
        { "stopped before it has ever caught up", Phase.Stopped, false, false, false },
        { "stopped after it has caught up", Phase.Stopped, true, false, false },
    };

    public static TheoryData<string> AnyMethod => new(["GET", "POST", "PUT", "PATCH", "DELETE", "QUERY", "OPTIONS", "ARCHIVE"]);

    [Theory]
    [MemberData(nameof(Verdicts))]
    public void JudgesEveryPhase(string name, Phase phase, bool hasCaughtUp, bool isReady, bool isAlive)
    {
        var status = new ProjectionStatus(phase, Start) { HasCaughtUp = hasCaughtUp };

        Assert.True(isReady == Health.IsReady(status), $"ready: {name}");
        Assert.True(isAlive == Health.IsAlive(status), $"alive: {name}");
    }

    [Theory]
    [InlineData("catching up")]
    [InlineData("reconnecting")]
    public async Task IsNotReadyWhileAProjectionHasNeverCaughtUpButAlive(string phase)
    {
        var run = Run("catalog");
        if (phase == "reconnecting")
        {
            run.Disrupted(Unreachable());
        }

        await using var application = await StartAsync(run);

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.False(body.GetProperty("isReady").GetBoolean());

        (status, body) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("isAlive").GetBoolean());
    }

    [Fact]
    public async Task IsReadyAndAliveOnceEveryProjectionIsLive()
    {
        await using var application = await StartAsync(Live("catalog"), Live("loans"));

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("isReady").GetBoolean());
        Assert.Equal("live", ProjectionOf(body, "catalog").GetProperty("phase").GetString());
        Assert.True(ProjectionOf(body, "catalog").GetProperty("hasCaughtUp").GetBoolean());

        (status, body) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("isAlive").GetBoolean());
    }

    [Fact]
    public async Task StaysReadyAndAliveWhileAProjectionReconnectsAfterItHasCaughtUp()
    {
        var run = Live("catalog");
        run.Disrupted(Unreachable());

        await using var application = await StartAsync(run);

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("isReady").GetBoolean());
        Assert.Equal("reconnecting", ProjectionOf(body, "catalog").GetProperty("phase").GetString());
        Assert.Equal(1, ProjectionOf(body, "catalog").GetProperty("attempts").GetInt32());

        (status, _) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Theory]
    [InlineData("ended")]
    [InlineData("failed")]
    public async Task IsNeitherReadyNorAliveOnceAProjectionHasStopped(string ending)
    {
        var run = Live("catalog");
        run.Stop(ending == "failed" ? new InvalidOperationException("The checkpoint is broken.") : null, CancellationToken.None);

        await using var application = await StartAsync(run);

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.False(body.GetProperty("isReady").GetBoolean());
        Assert.Equal("stopped", ProjectionOf(body, "catalog").GetProperty("phase").GetString());

        (status, body) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.False(body.GetProperty("isAlive").GetBoolean());
    }

    // The stopped run comes first as well as last, so that judging by either end of the list alone
    // does not pass.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task JudgesByEveryProjection(bool isStoppedLast)
    {
        var (catalog, loans) = (Live("catalog"), Stopped("loans"));

        await using var application = await StartAsync(isStoppedLast ? [catalog, loans] : [loans, catalog]);

        var (status, body) = await AskAsync(application, ReadyPath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("live", ProjectionOf(body, "catalog").GetProperty("phase").GetString());
        Assert.Equal("stopped", ProjectionOf(body, "loans").GetProperty("phase").GetString());

        (status, _) = await AskAsync(application, AlivePath);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
    }

    [Fact]
    public async Task IsReadyAndAliveWithoutAnyProjection()
    {
        await using var application = await StartAsync();

        using var ready = await SendAsync(application, "GET", ReadyPath);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("{\"isReady\":true,\"projections\":{}}\n", await BodyOf(ready));

        using var alive = await SendAsync(application, "GET", AlivePath);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal("{\"isAlive\":true,\"projections\":{}}\n", await BodyOf(alive));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnswersWithJsonThatMustNotBeCached(bool isHealthy)
    {
        await using var application = await StartAsync(isHealthy ? Live("catalog") : Stopped("catalog"));

        foreach (var path in new[] { ReadyPath, AlivePath })
        {
            using var response = await SendAsync(application, "GET", path);

            Assert.Equal(isHealthy ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.ToString());
            Assert.Equal("no-store", CacheControlOf(response));
        }
    }

    [Fact]
    public async Task TellsWhereEachProjectionStandsButNotWhy()
    {
        var run = Live("catalog");
        run.Committed("42");
        run.Disrupted(Unreachable());

        await using var application = await StartAsync(run);
        using var response = await SendAsync(application, "GET", AlivePath);
        var body = await BodyOf(response);

        Assert.Equal(
            "{\"isAlive\":true,\"projections\":{\"catalog\":{\"phase\":\"reconnecting\",\"since\":\"2026-12-07T10:00:00.1234567Z\",\"hasCaughtUp\":true,\"attempts\":1,\"revision\":\"42\"}}}\n",
            body);
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TellsAProjectionThatHasCommittedNothingByAnEmptyRevision()
    {
        await using var application = await StartAsync(Run("catalog"));

        var (_, body) = await AskAsync(application, ReadyPath);

        Assert.Equal("catching-up", ProjectionOf(body, "catalog").GetProperty("phase").GetString());
        Assert.Equal("", ProjectionOf(body, "catalog").GetProperty("revision").GetString());
    }

    // The fraction of a second is written as precisely as it is known, without the zeros it ends
    // with, and left out if there is none, as in Go.
    [Theory]
    [InlineData(0, "2026-12-07T10:00:05Z")]
    [InlineData(5_000_000, "2026-12-07T10:00:05.5Z")]
    [InlineData(1, "2026-12-07T10:00:05.0000001Z")]
    public async Task WritesWhenThePhaseBeganInUtc(long ticks, string since)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 5, TimeSpan.Zero).AddTicks(ticks));

        await using var application = await StartAsync(new ProjectionRun("catalog", "/books", time));

        var (_, body) = await AskAsync(application, ReadyPath);

        Assert.Equal(since, ProjectionOf(body, "catalog").GetProperty("since").GetString());
    }

    // The names are ordered by their characters, as in Go and Rust, so that the answer is the same
    // whatever order the runs were handed over in.
    [Fact]
    public async Task ListsTheProjectionsInTheOrderOfTheirNames()
    {
        await using var application = await StartAsync(Live("loans"), Live("catalog"), Live("Members"));

        var (_, body) = await AskAsync(application, ReadyPath);

        Assert.Equal(["Members", "catalog", "loans"], body.GetProperty("projections").EnumerateObject().Select(projection => projection.Name));
    }

    [Fact]
    public async Task WritesTheNamesAsJson()
    {
        const string name = "Bücher \"neu\" <2026>";

        await using var application = await StartAsync(Live(name));

        var (_, body) = await AskAsync(application, ReadyPath);

        Assert.Equal(name, Assert.Single(body.GetProperty("projections").EnumerateObject()).Name);
    }

    [Fact]
    public async Task KeepsWatchingTheProjectionsItWasGiven()
    {
        var run = Run("catalog");

        await using var application = await StartAsync(run);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await AskAsync(application, ReadyPath)).Status);

        run.CaughtUpNow();
        Assert.Equal(HttpStatusCode.OK, (await AskAsync(application, ReadyPath)).Status);

        run.Stop(null, CancellationToken.None);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await AskAsync(application, ReadyPath)).Status);
    }

    [Fact]
    public async Task KeepsWatchingTheProjectionsItWasGivenWhenTheirListChangesLater()
    {
        var run = Live("catalog");
        List<ProjectionRun> runs = [run];

        await using var application = await TestApplication.StartAsync(application => application.MapLiveness(AlivePath, runs));
        runs[0] = Live("loans");
        runs.Add(Live("members"));
        run.Stop(null, CancellationToken.None);

        var (status, body) = await AskAsync(application, AlivePath);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(["catalog"], body.GetProperty("projections").EnumerateObject().Select(projection => projection.Name));
    }

    [Theory]
    [MemberData(nameof(AnyMethod))]
    public async Task AnswersAnyMethod(string method)
    {
        await using var application = await StartAsync(Run("catalog"));

        foreach (var path in new[] { ReadyPath, AlivePath })
        {
            using var response = await SendAsync(application, method, path);
            using var body = JsonDocument.Parse(await BodyOf(response));

            Assert.Equal(path == ReadyPath ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(path == AlivePath, body.RootElement.GetProperty(path == ReadyPath ? "isReady" : "isAlive").GetBoolean());
        }
    }

    // An answer to HEAD has no body, which the server drops, so only its status tells anything.
    [Fact]
    public async Task AnswersHead()
    {
        await using var application = await StartAsync(Run("catalog"));

        using var ready = await SendAsync(application, "HEAD", ReadyPath);
        using var alive = await SendAsync(application, "HEAD", AlivePath);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThrowsForAProjectionWithoutARun(bool isReadiness)
    {
        await using var application = WebApplication.CreateSlimBuilder().Build();
        ProjectionRun?[] runs = [Live("catalog"), null];

        var exception = Assert.Throws<ArgumentException>(() => Map(application, isReadiness, runs));

        Assert.Equal("runs", exception.ParamName);
        Assert.StartsWith("The projection 1 has no run.", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThrowsForAProjectionWithoutAName(bool isReadiness)
    {
        await using var application = WebApplication.CreateSlimBuilder().Build();

        var exception = Assert.Throws<ArgumentException>(() => Map(application, isReadiness, [Live("catalog"), Run(null)]));

        Assert.Equal("runs", exception.ParamName);
        Assert.StartsWith("The projection 1 has no name, give it one with ProjectionOptions.Name.", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThrowsForTwoProjectionsOfTheSameName(bool isReadiness)
    {
        await using var application = WebApplication.CreateSlimBuilder().Build();

        var exception = Assert.Throws<ArgumentException>(() => Map(application, isReadiness, [Live("catalog"), Live("loans"), Run("catalog")]));

        Assert.Equal("runs", exception.ParamName);
        Assert.StartsWith("Two projections are named 'catalog'.", exception.Message, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        await using var application = WebApplication.CreateSlimBuilder().Build();
        ProjectionRun[] runs = [];

        Assert.Equal("endpoints", Assert.Throws<ArgumentNullException>(() => HttpApiEndpointRouteBuilderExtensions.MapReadiness(null!, ReadyPath)).ParamName);
        Assert.Equal("endpoints", Assert.Throws<ArgumentNullException>(() => HttpApiEndpointRouteBuilderExtensions.MapReadiness(null!, ReadyPath, runs)).ParamName);
        Assert.Equal("endpoints", Assert.Throws<ArgumentNullException>(() => HttpApiEndpointRouteBuilderExtensions.MapLiveness(null!, AlivePath)).ParamName);
        Assert.Equal("endpoints", Assert.Throws<ArgumentNullException>(() => HttpApiEndpointRouteBuilderExtensions.MapLiveness(null!, AlivePath, runs)).ParamName);

        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => application.MapReadiness(null!)).ParamName);
        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => application.MapReadiness(null!, runs)).ParamName);
        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => application.MapLiveness(null!)).ParamName);
        Assert.Equal("pattern", Assert.Throws<ArgumentNullException>(() => application.MapLiveness(null!, runs)).ParamName);

        Assert.Equal("runs", Assert.Throws<ArgumentNullException>(() => application.MapReadiness(ReadyPath, null!)).ParamName);
        Assert.Equal("runs", Assert.Throws<ArgumentNullException>(() => application.MapLiveness(AlivePath, null!)).ParamName);
    }

    // A failure whose text names an internal address, as the failure to reach a database does.
    private static HttpRequestException Unreachable() => new("Connection refused (127.0.0.1:3000).");

    private static Task<WebApplication> StartAsync(params ProjectionRun[] runs) =>
        TestApplication.StartAsync(application =>
        {
            application.MapReadiness(ReadyPath, runs);
            application.MapLiveness(AlivePath, runs);
        });

    private static async Task<(HttpStatusCode Status, JsonElement Body)> AskAsync(WebApplication application, string path)
    {
        using var response = await SendAsync(application, "GET", path);
        using var body = JsonDocument.Parse(await BodyOf(response));

        return (response.StatusCode, body.RootElement.Clone());
    }

    private static JsonElement ProjectionOf(JsonElement body, string name) => body.GetProperty("projections").GetProperty(name);

    // The runs hold null where a caller without nullable reference types can pass it.
    private static void Map(IEndpointRouteBuilder endpoints, bool isReadiness, IEnumerable<ProjectionRun?> runs)
    {
        var given = runs.Select(run => run!);

        if (isReadiness)
        {
            endpoints.MapReadiness(ReadyPath, given);
        }
        else
        {
            endpoints.MapLiveness(AlivePath, given);
        }
    }

    private ProjectionRun Run(string? name) => new(name, "/books", _time);

    private ProjectionRun Live(string name)
    {
        var run = Run(name);
        run.CaughtUpNow();

        return run;
    }

    private ProjectionRun Stopped(string name)
    {
        var run = Live(name);
        run.Stop(null, CancellationToken.None);

        return run;
    }
}
