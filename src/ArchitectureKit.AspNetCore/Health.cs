using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ArchitectureKit.DependencyInjection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.AspNetCore;

// Answers whether the projections of an application are ready, or alive, for the probes of an
// orchestrator such as Kubernetes. The answer lists the projections by their names, so a run
// without a name, and two runs of the same name, are a mistake of the application, which is
// refused while the endpoints are mapped rather than with the first request.
internal static class Health
{
    public static readonly Verdict Readiness = new("isReady", IsReady, nameof(HttpApiEndpointRouteBuilderExtensions.MapReadiness));

    public static readonly Verdict Liveness = new("isAlive", IsAlive, nameof(HttpApiEndpointRouteBuilderExtensions.MapLiveness));

    // Where a projection stands before its run has been started: it has not caught up for the first
    // time. Only the verdict looks at it, so when it began does not matter.
    private static readonly ProjectionStatus NotStarted = new(Phase.CatchingUp, DateTimeOffset.MinValue);

    // A projection that reconnects after it has caught up keeps the application ready: its view is
    // behind, but consistent, and every instance shares the database it waits for, so taking them
    // all out would answer nothing instead of something that is behind.
    public static bool IsReady(ProjectionStatus status) => status.HasCaughtUp && status.Phase != Phase.Stopped;

    // A projection that catches up or reconnects keeps the application alive, since a restart would
    // only start that over. One that has stopped never changes its view again, and a restart builds
    // it anew, with a configuration that may have been fixed in the meantime.
    public static bool IsAlive(ProjectionStatus status) => status.Phase != Phase.Stopped;

    // Answers about the given runs. It keeps a list of its own, so that changing the given one later
    // does not change what it watches. A run that is missing is checked at its position, together
    // with the names, so that the first mistake in the list is the one that is named.
    //
    // The runs of the projections that are registered with the container are refused rather than
    // read with every request, since they are empty while the endpoints are mapped, so a list of
    // its own would watch none of them, and the endpoint without runs already judges by them.
    public static RequestDelegate Given(IEnumerable<ProjectionRun> runs, Verdict verdict)
    {
        if (runs is ProjectionRuns)
        {
            throw new ArgumentException(
                $"The runs of the projections that are registered with the container are started only once the application starts, so the endpoint would watch none of them; use the overload of {verdict.Method} without runs instead.",
                nameof(runs));
        }

        ProjectionRun?[] given = [.. runs];

        var names = NamesOf(
            given.Select((run, position) => run is null ? throw new ArgumentException($"The projection {position} has no run.", nameof(runs)) : run.Name),
            position => new ArgumentException($"The projection {position} has no name, give it one with ProjectionOptions.Name.", nameof(runs)),
            name => new ArgumentException($"Two projections are named {Quoted.Of(name)}.", nameof(runs)));
        (string Name, ProjectionRun Run)[] projections = [.. names.Zip(given.OfType<ProjectionRun>())];

        return httpContext => AnswerAsync(httpContext, verdict, projections);
    }

    // Answers about the runs of the projections that are registered with the container. The runs
    // exist only once the application has started them, so they are read with every request. Their
    // names are known once they are registered, though, so they are checked right away. The runs
    // come in the order the projections were registered, so each of them is named by the
    // registration at its position.
    //
    // A WebApplication starts the runs before its server takes the first request, but a generic
    // host whose services are registered after ConfigureWebHostDefaults starts its server first.
    // Until the runs are started, the projections are judged as projections that catch up for the
    // first time, so that the application is not taken for ready while no view is built. They are
    // not listed, since they have no status yet. The application starts all runs at once, so the
    // runs that one request reads are either none or all of them.
    public static RequestDelegate Registered(IServiceProvider services, Verdict verdict)
    {
        var names = NamesOf(
            services.GetServices<ProjectionRegistration>().Select(registration => registration.Name),
            position => new InvalidOperationException($"The projection {position} that is registered with the container has no name, give it one with ProjectionOptions.Name."),
            name => new InvalidOperationException($"Two projections that are registered with the container are named {Quoted.Of(name)}."));

        // Without the store and without any projection that is registered, the container has no
        // runs at all.
        IReadOnlyList<ProjectionRun> runs = services.GetService<ProjectionRuns>() ?? [];

        return httpContext =>
        {
            ProjectionRun[] started = [.. runs];

            if (started.Length < names.Length)
            {
                return WriteAsync(httpContext, verdict, verdict.IsHealthy(NotStarted), []);
            }

            return AnswerAsync(httpContext, verdict, names.Zip(started));
        };
    }

    // Checks that every projection has a name, and that no name is given twice, in the order the
    // projections were handed over.
    private static string[] NamesOf(IEnumerable<string?> names, Func<int, Exception> withoutName, Func<string, Exception> givenTwice)
    {
        var checkedNames = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            if (name is null)
            {
                throw withoutName(checkedNames.Count);
            }

            if (!seen.Add(name))
            {
                throw givenTwice(name);
            }

            checkedNames.Add(name);
        }

        return [.. checkedNames];
    }

    // Judges the application by where each of the runs stands at this moment.
    private static Task AnswerAsync(HttpContext httpContext, Verdict verdict, IEnumerable<(string Name, ProjectionRun Run)> projections)
    {
        var isHealthy = true;
        var statuses = new List<(string Name, ProjectionStatus Status)>();

        foreach (var (name, run) in projections)
        {
            var status = run.Status;

            isHealthy = isHealthy && verdict.IsHealthy(status);
            statuses.Add((name, status));
        }

        return WriteAsync(httpContext, verdict, isHealthy, statuses);
    }

    // Tells where each projection stands, but not why it reconnects or has stopped, since health
    // checks are usually reachable without signing in, and the reason may name internal addresses.
    // The application logs it instead. The projections are ordered by their names, as in Go and
    // Rust, so that the answer is the same whatever order the runs were handed over in. When a
    // phase began is written in UTC, with a Z, as Go writes a time in UTC, rather than with the
    // offset +00:00, as System.Text.Json writes one.
    private static Task WriteAsync(HttpContext httpContext, Verdict verdict, bool isHealthy, List<(string Name, ProjectionStatus Status)> statuses)
    {
        statuses.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));

        return KitAnswer.WriteObjectAsync(httpContext, isHealthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable, writer =>
        {
            writer.WriteBoolean(verdict.Key, isHealthy);
            writer.WriteStartObject("projections");

            foreach (var (name, status) in statuses)
            {
                writer.WriteStartObject(name);
                writer.WriteString("phase", WireNameOf(status.Phase));
                writer.WriteString("since", status.Since.UtcDateTime);
                writer.WriteBoolean("hasCaughtUp", status.HasCaughtUp);
                writer.WriteNumber("attempts", status.Attempts);
                writer.WriteString("revision", status.Revision ?? "");
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        });
    }

    private static string WireNameOf(Phase phase) => phase switch
    {
        Phase.CatchingUp => "catching-up",
        Phase.Live => "live",
        Phase.Reconnecting => "reconnecting",
        Phase.Stopped => "stopped",
        _ => throw new ArgumentOutOfRangeException(nameof(phase), phase, "The phase is unknown."),
    };

    // What a probe asks: the key that the answer tells it by, how a projection is judged, and the
    // method that maps the endpoint for it, which a refusal names.
    public sealed record Verdict(string Key, Func<ProjectionStatus, bool> IsHealthy, string Method);
}
