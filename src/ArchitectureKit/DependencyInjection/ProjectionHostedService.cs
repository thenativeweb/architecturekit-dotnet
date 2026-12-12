using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArchitectureKit.DependencyInjection;

// How a projection that is registered with the container is started, with the store, and with
// the token that stops it. It carries the name of the projection, which is known once it is
// registered, so that health can check the names while the endpoints are mapped, long before the
// application starts the runs that carry them.
internal sealed record ProjectionRegistration(string? Name, Func<IServiceProvider, Store, CancellationToken, StartedProjection> Start);

// A run, with the projection that the kit created for it, since the container holds none, or
// null for one that the container holds or that a function of the application creates. Only the
// kit knows a projection it created, so it disposes of it, while the others are left to their
// owners, who would dispose of them a second time.
internal sealed record StartedProjection(ProjectionRun Run, object? Created);

// Starts the projections that are registered with the container once the application starts, and
// stops them once it stops. It is one service for all projections, so that it hands out all their
// runs at once, in the order they were registered. It logs with the category of the store, which
// logs the reconnects of the same runs.
internal sealed class ProjectionHostedService(
    IEnumerable<ProjectionRegistration> registrations,
    IServiceProvider serviceProvider,
    Store store,
    ProjectionRuns runs,
    IHostApplicationLifetime lifetime,
    ILogger<Store> logger) : IHostedService, IDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    private ProjectionRun[] _started = [];

    private Task[] _watching = [];

    // Starting does not wait for the projections to catch up, since an application that waited
    // for its read models while starting would not even answer health checks until then. The
    // projections are created now, rather than when they are registered, from the root of the
    // container, since they run as long as the application does. Each run is watched as soon as it
    // has started, so that the projection that the kit created for it is disposed of once the run
    // has ended, even if a projection after it cannot be created, which fails the start.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        List<ProjectionRun> started = [];
        List<Task> watching = [];

        foreach (var registration in registrations)
        {
            var projection = registration.Start(serviceProvider, store, _stopping.Token);

            started.Add(projection.Run);
            watching.Add(WatchAsync(projection));
        }

        _started = [.. started];
        runs.Replace(_started);
        _watching = [.. watching];

        return Task.CompletedTask;
    }

    // Stopping waits until the runs have ended, or until its token is canceled, since the
    // application should no longer stop gracefully then, as a BackgroundService does, and it does
    // not throw for that. It waits for the watching of the runs rather than for the runs alone, so
    // that a run that failed meanwhile has been logged once stopping is done.
    //
    // A run that failed is thrown on .NET 11 only, as the host does there for a BackgroundService
    // that failed, so that the application does not end with the exit code of a success. On .NET
    // 10, the host throws nothing for a BackgroundService, and so the kit throws nothing either.
    // The host only knows the BackgroundServices it holds itself, so the kit throws from here,
    // which the host passes on from RunAsync, StopAsync, and WaitForShutdownAsync.
    //
    // The watching of a run disposes of the projection that the kit created for it, so a failure to
    // dispose of one is thrown as well, as the container throws a failure to dispose of what it
    // holds, unless a run failed on .NET 11, whose failure says why the application stopped. Only
    // the watching that has ended is asked for it, since the rest ends once the application has
    // given up waiting, and its failure is lost then, as that of a BackgroundService is.
    //
    // A failure is handed back as a task that is faulted, rather than thrown from an asynchronous
    // method, since a failure that is an OperationCanceledException, such as the timeout of an
    // HttpClient, would cancel the task instead. A host that stops its services concurrently takes
    // a canceled task for a cancellation of its own, and loses the failure, while awaiting a faulted
    // task throws the failure as it is.
    public Task StopAsync(CancellationToken cancellationToken) => StopRunsAsync(cancellationToken).Unwrap();

    private async Task<Task> StopRunsAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);

        await Task.WhenAll(_watching).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

#if NET11_0_OR_GREATER
        if (FailureOfRuns() is { } failure)
        {
            return Task.FromException(failure);
        }
#endif

        try
        {
            await Task.WhenAll(_watching.Where(watching => watching.IsCompleted)).ConfigureAwait(false);
        }
        catch (Exception disposeFailure)
        {
            return Task.FromException(disposeFailure);
        }

        return Task.CompletedTask;
    }

#if NET11_0_OR_GREATER
    // A single failure is handed back as it is, as the host throws the failure of a single
    // BackgroundService, while several come together, in the order the projections were
    // registered.
    private Exception? FailureOfRuns()
    {
        Exception[] failures = [.. _started.Select(FailureOf).OfType<Exception>()];

        return failures.Length switch
        {
            0 => null,
            1 => failures[0],
            _ => new AggregateException("Several projections failed, so the application stopped.", failures),
        };
    }
#endif

    // The host does not stop a service whose start failed, so the runs that were started before
    // a projection that could not be created would go on. Disposing stops them, since the host
    // disposes of its services in any case, and stopping them twice changes nothing.
    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }

    // A run tries again by itself whatever may pass, so a run that ends with a failure has failed
    // for good, and its read model would answer from where it stopped from now on. Rather than
    // that, the application stops, as it does when a BackgroundService fails, so that whatever
    // runs the application can start it anew. A run that ends because the application stops has no
    // failure, so it stops nothing.
    //
    // Once the run has ended, nothing uses its projection anymore, so the projection that the kit
    // created for it is disposed of then, after the application has been asked to stop, so that a
    // projection that takes long to be disposed of does not hold that up.
    private async Task WatchAsync(StartedProjection started)
    {
        var run = started.Run;

        await run.Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (FailureOf(run) is { } failure)
        {
            if (run.Name is null)
            {
                StoreLog.UnnamedProjectionStopsTheApplication(logger, failure, run.Subject);
            }
            else
            {
                StoreLog.ProjectionStopsTheApplication(logger, failure, run.Name, run.Subject);
            }

            lifetime.StopApplication();
        }

        await DisposeOfCreatedAsync(started.Created).ConfigureAwait(false);
    }

    // Asynchronously, if it can, as the container disposes of what it holds.
    private static async ValueTask DisposeOfCreatedAsync(object? created)
    {
        if (created is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else if (created is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    // The failure that a run ended with, or null for a run that ended because the application
    // stopped, or that has not ended yet.
    private static Exception? FailureOf(ProjectionRun run) => run.Completion.Exception?.InnerException;
}
