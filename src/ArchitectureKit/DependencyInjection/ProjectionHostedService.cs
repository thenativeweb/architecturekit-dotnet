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
internal sealed record ProjectionRegistration(string? Name, Func<IServiceProvider, Store, CancellationToken, ProjectionRun> Start);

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

    private Task[] _watching = [];

    // Starting does not wait for the projections to catch up, since an application that waited
    // for its read models while starting would not even answer health checks until then. The
    // projections are created now, rather than when they are registered, from the root of the
    // container, since they run as long as the application does.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ProjectionRun[] started = [.. registrations.Select(registration => registration.Start(serviceProvider, store, _stopping.Token))];

        runs.Replace(started);
        _watching = [.. started.Select(WatchAsync)];

        return Task.CompletedTask;
    }

    // Stopping waits until the runs have ended, or until its token is canceled, since the
    // application should no longer stop gracefully then, as a BackgroundService does. It throws
    // neither then nor for a run that failed, again as a BackgroundService does, since such a run
    // has been logged already. It waits for the watching of the runs rather than for the runs
    // alone, so that a run that failed meanwhile has been logged once stopping is done.
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);

        await Task.WhenAll(_watching).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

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
    private async Task WatchAsync(ProjectionRun run)
    {
        await run.Completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        if (run.Completion.Exception?.InnerException is not { } failure)
        {
            return;
        }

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
}
