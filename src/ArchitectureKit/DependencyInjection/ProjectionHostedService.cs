using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;

namespace ArchitectureKit.DependencyInjection;

// How a projection that is registered with the container is started, with the store, and with
// the token that stops it.
internal sealed record ProjectionRegistration(Func<IServiceProvider, Store, CancellationToken, ProjectionRun> Start);

// Starts the projections that are registered with the container once the application starts, and
// stops them once it stops. It is one service for all projections, so that it hands out all their
// runs at once, in the order they were registered.
internal sealed class ProjectionHostedService(
    IEnumerable<ProjectionRegistration> registrations,
    IServiceProvider serviceProvider,
    Store store,
    ProjectionRuns runs) : IHostedService, IDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    // Starting does not wait for the projections to catch up, since an application that waited
    // for its read models while starting would not even answer health checks until then. The
    // projections are created now, rather than when they are registered, from the root of the
    // container, since they run as long as the application does.
    public Task StartAsync(CancellationToken cancellationToken)
    {
        runs.Replace([.. registrations.Select(registration => registration.Start(serviceProvider, store, _stopping.Token))]);

        return Task.CompletedTask;
    }

    // Stopping waits until the runs have ended, or until its token is canceled, since the
    // application should no longer stop gracefully then, as a BackgroundService does. It throws
    // neither then nor for a run that failed, again as a BackgroundService does.
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);

        await Task.WhenAll(runs.Select(run => run.Completion)).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    public void Dispose() => _stopping.Dispose();
}
