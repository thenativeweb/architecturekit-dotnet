using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.DependencyInjection;
using EventSourcingDb.DependencyInjection;
using EventSourcingDb.Types;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

public class ProjectionHostingTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var services = new ServiceCollection();
        var subjects = Subjects.Exact("/books");

        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddProjection<Collecting>(null!, subjects));
        Assert.Throws<ArgumentNullException>(() => services.AddProjection<Collecting>(null!));
        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddProjection(null!, subjects, _ => new Collecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddProjection(null!, _ => new Collecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddProjection(subjects, null!));

        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddResumableProjection<ResumableCollecting>(null!, subjects));
        Assert.Throws<ArgumentNullException>(() => services.AddResumableProjection<ResumableCollecting>(null!));
        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddResumableProjection(null!, subjects, _ => new ResumableCollecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddResumableProjection(null!, _ => new ResumableCollecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddResumableProjection(subjects, null!));

        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddTransactionalProjection<TransactionalCollecting>(null!, subjects));
        Assert.Throws<ArgumentNullException>(() => services.AddTransactionalProjection<TransactionalCollecting>(null!));
        Assert.Throws<ArgumentNullException>(() => ArchitectureKit.DependencyInjection.ServiceCollectionExtensions.AddTransactionalProjection(null!, subjects, _ => new TransactionalCollecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddTransactionalProjection(null!, _ => new TransactionalCollecting()));
        Assert.Throws<ArgumentNullException>(() => services.AddTransactionalProjection(subjects, null!));
    }

    [Fact]
    public void ReturnsTheServicesToGoOnWith()
    {
        var services = new ServiceCollection();
        var subjects = Subjects.Exact("/books");

        Assert.Same(services, services.AddProjection<Collecting>(subjects));
        Assert.Same(services, services.AddProjection(subjects, _ => new Collecting()));
        Assert.Same(services, services.AddResumableProjection<ResumableCollecting>(subjects));
        Assert.Same(services, services.AddResumableProjection(subjects, _ => new ResumableCollecting()));
        Assert.Same(services, services.AddTransactionalProjection<TransactionalCollecting>(subjects));
        Assert.Same(services, services.AddTransactionalProjection(subjects, _ => new TransactionalCollecting()));
    }

    // An empty name would only fail once the application starts, far from where it was given.
    [Fact]
    public void RefusesAnEmptyNameWhenTheProjectionIsRegistered()
    {
        var services = new ServiceCollection();
        var options = new ProjectionOptions { Name = "" };

        var exception = Assert.Throws<ArgumentException>(() => services.AddProjection<Collecting>(Subjects.Exact("/books"), options));

        Assert.Equal("options", exception.ParamName);
        Assert.StartsWith("The option Name needs a name that is not empty.", exception.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => services.AddProjection(Subjects.Exact("/books"), _ => new Collecting(), options));
        Assert.Throws<ArgumentException>(() => services.AddResumableProjection<ResumableCollecting>(Subjects.Exact("/books"), options));
        Assert.Throws<ArgumentException>(() => services.AddResumableProjection(Subjects.Exact("/books"), _ => new ResumableCollecting(), options));
        Assert.Throws<ArgumentException>(() => services.AddTransactionalProjection<TransactionalCollecting>(Subjects.Exact("/books"), options));
        Assert.Throws<ArgumentException>(() => services.AddTransactionalProjection(Subjects.Exact("/books"), _ => new TransactionalCollecting(), options));
    }

    [Fact]
    public async Task StartsTheProjectionsWithTheApplicationAndHandsOutTheirRuns()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"));
        var builder = Builder();
        builder.Services.AddSingleton<Collecting>();
        builder.Services.AddProjection<Collecting>(Subjects.Exact(subject), new ProjectionOptions { Name = "catalog" });
        using var host = builder.Build();
        var runs = host.Services.GetRequiredService<ProjectionRuns>();

        Assert.Empty(runs);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(runs, TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        var run = Assert.Single(runs);
        Assert.Equal("catalog", run.Name);
        Assert.Equal(stored, host.Services.GetRequiredService<Collecting>().Applied);

        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.True(run.Completion.IsCompletedSuccessfully);
        Assert.Equal(Phase.Stopped, run.Status.Phase);
    }

    [Fact]
    public async Task CreatesAProjectionThatIsNotRegisteredWithTheServicesItNeeds()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"));
        var journal = new Journal();
        var builder = Builder();
        builder.Services.AddSingleton(journal);
        builder.Services.AddProjection<JournalingProjection>(Subjects.Exact(subject));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(stored, journal.Applied);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CreatesTheProjectionWithTheFunctionOnceTheApplicationStarts()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"));
        var journal = new Journal();
        var created = 0;
        var builder = Builder();
        builder.Services.AddSingleton(journal);
        builder.Services.AddProjection(Subjects.Exact(subject), serviceProvider =>
        {
            Interlocked.Increment(ref created);

            return new JournalingProjection(serviceProvider.GetRequiredService<Journal>());
        });
        using var host = builder.Build();

        Assert.Equal(0, created);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(1, created);
        Assert.Equal(stored, journal.Applied);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunsAResumableProjectionFromItsCheckpoint()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookBorrowed("john"));
        var registered = new ResumableCollecting(stored[0]);
        var created = new ResumableCollecting(stored[1]);
        var builder = Builder();
        builder.Services.AddSingleton(registered);
        builder.Services.AddResumableProjection<ResumableCollecting>(Subjects.Exact(subject));
        builder.Services.AddResumableProjection(Subjects.Exact(subject), _ => created);
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(stored[1..], registered.Applied);
        Assert.Equal(stored[1..], registered.Saved);
        Assert.Equal(stored[2..], created.Applied);
        Assert.Equal([stored[2]], created.Saved);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task RunsATransactionalProjectionInTransactions()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"), new BookBorrowed("jane"), new BookBorrowed("john"));
        var registered = new TransactionalCollecting { BatchSize = 2 };
        var created = new TransactionalCollecting { BatchSize = 3 };
        var builder = Builder();
        builder.Services.AddSingleton(registered);
        builder.Services.AddTransactionalProjection<TransactionalCollecting>(Subjects.Exact(subject));
        builder.Services.AddTransactionalProjection(Subjects.Exact(subject), _ => created);
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(stored, registered.Applied);
        Assert.Equal([stored[1], stored[2]], registered.Commits);
        Assert.Equal(stored, created.Applied);
        Assert.Equal([stored[2]], created.Commits);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // The container does not know a projection that is created for the application since it holds
    // none, so the kit disposes of it once its run has ended, asynchronously if it can.
    [Fact]
    public async Task DisposesOfTheProjectionsItCreatesOnceTheirRunsHaveEnded()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var disposals = new Disposals();
        var builder = Builder();
        builder.Services.AddSingleton(disposals);
        builder.Services.AddProjection<DisposableProjection>(Subjects.Exact(subject));
        builder.Services.AddResumableProjection<AsyncDisposableResumable>(Subjects.Exact(subject));
        builder.Services.AddTransactionalProjection<DoublyDisposableTransactional>(Subjects.Exact(subject));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Empty(disposals.Disposed);

        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            ["AsyncDisposableResumable.DisposeAsync", "DisposableProjection.Dispose", "DoublyDisposableTransactional.DisposeAsync"],
            disposals.Disposed.Order());
    }

    [Fact]
    public async Task LeavesAProjectionThatTheContainerHoldsToTheContainer()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var disposals = new Disposals();
        var builder = Builder();
        builder.Services.AddSingleton(disposals);
        builder.Services.AddSingleton<DisposableProjection>();
        builder.Services.AddProjection<DisposableProjection>(Subjects.Exact(subject));
        var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(disposals.Disposed);

        host.Dispose();

        Assert.Equal(["DisposableProjection.Dispose"], disposals.Disposed);
    }

    [Fact]
    public async Task LeavesAProjectionThatTheFunctionCreatesToItsOwner()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var disposals = new Disposals();
        var projection = new DisposableProjection(disposals);
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => projection);
        var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
        host.Dispose();

        Assert.Empty(disposals.Disposed);
    }

    // A run that has not ended once the application should no longer stop gracefully may still use
    // its projection, so the projection is disposed of only once the run has ended, whenever that is.
    [Fact]
    public async Task DisposesOfAProjectionItCreatesOnlyOnceItsRunHasEnded()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var disposals = new Disposals();
        var gate = new Gate();
        var builder = Builder();
        builder.Services.AddSingleton(disposals);
        builder.Services.AddSingleton(gate);
        builder.Services.AddProjection<GatedProjection>(Subjects.Exact(subject));
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        await gate.IsApplying.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

        await Assert.Single(host.Services.GetServices<IHostedService>()).StopAsync(new CancellationToken(canceled: true));

        Assert.Empty(disposals.Disposed);

        gate.Opening.SetResult();
        await disposals.FirstDisposal.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["GatedProjection.Dispose"], disposals.Disposed);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // The host does not stop an application that failed to start, but disposes of its services,
    // which stops the runs that were started before.
    [Fact]
    public async Task DisposesOfTheProjectionsItCreatedOnceAnApplicationThatFailedToStartIsDisposedOf()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var disposals = new Disposals();
        var failure = new InvalidOperationException("The catalog is missing.");
        var builder = Builder();
        builder.Services.AddSingleton(disposals);
        builder.Services.AddProjection<DisposableProjection>(Subjects.Exact(subject));
        builder.Services.AddProjection(Subjects.Exact(subject), _ => throw failure);
        var host = builder.Build();

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(TestContext.Current.CancellationToken)));
        Assert.Empty(disposals.Disposed);

        host.Dispose();
        await disposals.FirstDisposal.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["DisposableProjection.Dispose"], disposals.Disposed);
    }

    // The container passes on a failure to dispose of what it holds, and so does the kit for what
    // it created, once the application stops.
    [Fact]
    public async Task ThrowsTheFailureToDisposeOfAProjectionItCreatedOnceTheApplicationStops()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new InvalidOperationException("The connection is gone.");
        var builder = Builder();
        builder.Services.AddSingleton(failure);
        builder.Services.AddProjection<FailingToDisposeProjection>(Subjects.Exact(subject));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Same(failure, await Assert.ThrowsAnyAsync<Exception>(() => host.StopAsync(TestContext.Current.CancellationToken)));
    }

    // A failure to dispose of a projection may be a cancellation, which stopping hands back as a
    // failure rather than as a cancellation, since a host that stops its services concurrently
    // takes a task that is canceled for a cancellation of its own, and loses the failure.
    [Fact]
    public async Task HandsBackAFailureToDisposeOfAProjectionThatIsACancellationAsAFailure()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new OperationCanceledException("Closing the connection was canceled.");
        var builder = Builder();
        builder.Services.AddSingleton(failure);
        builder.Services.AddProjection<CanceledWhileDisposedProjection>(Subjects.Exact(subject));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        var stopping = Assert.Single(host.Services.GetServices<IHostedService>()).StopAsync(TestContext.Current.CancellationToken);
        await stopping.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        Assert.True(stopping.IsFaulted);
        Assert.Same(failure, stopping.Exception?.InnerException);
        Assert.Same(failure, await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.StopAsync(TestContext.Current.CancellationToken)));
    }

    // The projections share one hosted service, which starts each of them once.
    [Fact]
    public async Task HandsOutTheRunsInTheOrderTheProjectionsWereRegistered()
    {
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(UniqueNames.Subject("projection-hosting")), _ => new Collecting(), new ProjectionOptions { Name = "catalog" });
        builder.Services.AddProjection(Subjects.Exact(UniqueNames.Subject("projection-hosting")), _ => new Collecting(), new ProjectionOptions { Name = "loans" });
        builder.Services.AddProjection(Subjects.Exact(UniqueNames.Subject("projection-hosting")), _ => new Collecting(), new ProjectionOptions { Name = "readers" });
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        Assert.Single(host.Services.GetServices<IHostedService>());
        Assert.Equal(["catalog", "loans", "readers"], host.Services.GetRequiredService<ProjectionRuns>().Select(run => run.Name));

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // An application that waited for its read models while starting would not even answer health
    // checks until they have caught up.
    [Fact]
    public async Task DoesNotWaitForTheProjectionsToCatchUpWhileTheApplicationStarts()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From((_, cancellationToken) => gate.Task.WaitAsync(cancellationToken)));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var run = Assert.Single(host.Services.GetRequiredService<ProjectionRuns>());
        Assert.False(run.CaughtUp.IsCompleted);

        gate.SetResult();
        await run.CaughtUp.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StopsTheProjectionsAndWaitsForThemWhileTheApplicationStops()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var isApplying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From(async (_, cancellationToken) =>
        {
            isApplying.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        await isApplying.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        var run = Assert.Single(host.Services.GetRequiredService<ProjectionRuns>());
        Assert.True(run.Completion.IsCompletedSuccessfully);
        Assert.Equal(Phase.Stopped, run.Status.Phase);
    }

    // The token of stopping is canceled once the application should no longer stop gracefully, so
    // a projection that ignores its own token does not keep the application from stopping.
    [Fact]
    public async Task GivesUpWaitingForTheProjectionsOnceTheTokenOfStoppingIsCanceled()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var isApplying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From((_, _) =>
        {
            isApplying.TrySetResult();

            return gate.Task;
        }));
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
        await isApplying.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

        await Assert.Single(host.Services.GetServices<IHostedService>()).StopAsync(new CancellationToken(canceled: true));

        var run = Assert.Single(host.Services.GetRequiredService<ProjectionRuns>());
        Assert.False(run.Completion.IsCompleted);

        gate.SetResult();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // A projection that cannot be created fails the start of the application, which then does not
    // stop the projections that were started before it, but disposes of its services.
    [Fact]
    public async Task StopsTheProjectionsThatWereStartedOnceTheApplicationIsDisposedOf()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new InvalidOperationException("The catalog is missing.");
        var tokenOfApplying = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From(async (_, cancellationToken) =>
        {
            tokenOfApplying.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }));
        builder.Services.AddProjection(Subjects.Exact(subject), _ => throw failure);
        var host = builder.Build();

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(TestContext.Current.CancellationToken)));
        var token = await tokenOfApplying.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);
        Assert.False(token.IsCancellationRequested);

        host.Dispose();

        Assert.True(token.IsCancellationRequested);
    }

    // A projection that is transactional as well, but registered as another kind, would apply its
    // events outside of its transactions, so it fails the start of the application. It is refused
    // wherever its type becomes known: by the type it is registered with, by the projection that a
    // function creates, and by the projection that the container holds, which may be of a type
    // derived from the one it is registered with. The message names the way to register it, since
    // the application does not start it itself, and it names no parameter, since there is none.
    [Fact]
    public async Task FailsToStartAProjectionThatIsTransactionalAsWellButRegisteredAsAnotherKind()
    {
        const string Message = "The projection is transactional as well, and registering it like this would apply its events outside of its transactions, so use AddTransactionalProjection instead.";

        Action<IServiceCollection>[] registrations =
        [
            services => services.AddProjection<TransactionalAsWell.Plain>(Subjects.Exact("/books")),
            services => services.AddResumableProjection<TransactionalAsWell.Resumable>(Subjects.Exact("/books")),
            services => services.AddProjection(Subjects.Exact("/books"), _ => new TransactionalAsWell.Plain()),
            services => services.AddResumableProjection(Subjects.Exact("/books"), _ => new TransactionalAsWell.Resumable()),
            services => services
                .AddSingleton<PlainProjection>(new TransactionalPlainProjection())
                .AddProjection<PlainProjection>(Subjects.Exact("/books")),
            services => services
                .AddSingleton<ResumableProjection>(new TransactionalResumableProjection())
                .AddResumableProjection<ResumableProjection>(Subjects.Exact("/books")),
        ];

        foreach (var register in registrations)
        {
            var builder = Builder();
            register(builder.Services);
            using var host = builder.Build();

            var refusal = await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));

            Assert.Equal(Message, refusal.Message);
            Assert.Null(refusal.ParamName);
        }
    }

    // A projection that the kit would create for a registration that refuses it, since it is
    // transactional as well, has no run that would end, so it must not be left undisposed.
    [Fact]
    public async Task LeavesNoProjectionUndisposedWhoseStartIsRefused()
    {
        Action<IServiceCollection>[] registrations =
        [
            services => services.AddProjection<DisposableTransactionalAsWell>(Subjects.Exact("/books")),
            services => services.AddResumableProjection<DisposableTransactionalAsWell>(Subjects.Exact("/books")),
        ];

        foreach (var register in registrations)
        {
            var disposals = new Disposals();
            var builder = Builder();
            builder.Services.AddSingleton(disposals);
            register(builder.Services);
            var host = builder.Build();

            await Assert.ThrowsAsync<ArgumentException>(() => host.StartAsync(TestContext.Current.CancellationToken));
            host.Dispose();

            Assert.Equal(
                disposals.Disposed.Count(disposal => disposal.EndsWith(".Created", StringComparison.Ordinal)),
                disposals.Disposed.Count(disposal => disposal.EndsWith(".Dispose", StringComparison.Ordinal)));
        }
    }

    // A run tries again by itself whatever may pass, so a run that ends with a failure has failed
    // for good, and its read model would answer from where it stopped from now on.
    [Fact]
    public async Task LogsAndStopsTheApplicationOnceAProjectionHasFailedForGood()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        var stored = await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new InvalidOperationException("The shelf is on fire.");
        var builder = Builder();
        builder.Services.AddFakeLogging();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From((_, _) => throw failure), new ProjectionOptions { Name = "catalog" });
        using var host = builder.Build();
        var isStopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(isStopping.SetResult);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await isStopping.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var record = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(typeof(Store).FullName, record.Category);
        Assert.Equal(3, record.Id.Id);
        Assert.Equal($"The projection 'catalog' of the subject '{subject}' failed, so the application stops.", record.Message);
        var exception = Assert.IsType<ProjectionFailedException>(record.Exception);
        Assert.Equal(stored[0], exception.EventId);
        Assert.Same(failure, exception.InnerException);

        var thrown = await StopFailedAsync(host);
#if NET11_0_OR_GREATER
        Assert.Same(exception, thrown);
#endif
    }

    [Fact]
    public async Task NamesAProjectionWithoutANameByItsSubjectWhenItStopsTheApplication()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var builder = Builder();
        builder.Services.AddFakeLogging();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From((_, _) => throw new InvalidOperationException("The shelf is on fire.")));
        using var host = builder.Build();
        var isStopping = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(isStopping.SetResult);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await isStopping.Task.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var record = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
        Assert.Equal(4, record.Id.Id);
        Assert.Equal($"The projection of the subject '{subject}' failed, so the application stops.", record.Message);

        await StopFailedAsync(host);
    }

    // On .NET 11, the run of the application ends with the failure of a BackgroundService, so that
    // the process does not end with the exit code of a success, and so it does with the failure of
    // a projection. On .NET 10, it ends as usual, as it does there for a BackgroundService.
    [Fact]
    public async Task EndsTheRunOfTheApplicationWithTheFailureOfAProjectionAsForABackgroundService()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new InvalidOperationException("The shelf is on fire.");
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => Projection.From((_, _) => throw failure));
        using var host = builder.Build();

        var running = host.RunAsync(TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

#if NET11_0_OR_GREATER
        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => running);
        Assert.Same(failure, exception.InnerException);
#else
        await running;
#endif
    }

    // A run may fail with a cancellation that is no stopping, such as the timeout of an HttpClient,
    // which the run of the application ends with as well, also when the host stops its services
    // concurrently, which takes a task that is canceled for a cancellation of its own.
    [Fact]
    public async Task EndsTheRunOfTheApplicationWithAFailureThatIsACancellationAlsoWhenTheServicesStopConcurrently()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.", new TimeoutException());
        var builder = Builder();
        builder.Services.Configure<HostOptions>(options => options.ServicesStopConcurrently = true);
        builder.Services.AddResumableProjection(Subjects.Exact(subject), _ => new FailingToGetTheCheckpointProjection(failure));
        using var host = builder.Build();

        var running = host.RunAsync(TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

#if NET11_0_OR_GREATER
        Assert.Same(failure, await Assert.ThrowsAsync<TaskCanceledException>(() => running));
#else
        await running;
#endif
    }

    // Several runs that failed end the run of the application with all their failures, in the
    // order the projections were registered, as several failed BackgroundServices do.
    [Fact]
    public async Task EndsTheRunOfTheApplicationWithTheFailuresOfSeveralProjections()
    {
        var shelf = UniqueNames.Subject("projection-hosting");
        var cellar = UniqueNames.Subject("projection-hosting");
        await WriteAsync(shelf, new BookAcquired("2001"));
        await WriteAsync(cellar, new BookAcquired("2002"));
        var builder = Builder();
        builder.Services.AddProjection(Subjects.Exact(shelf), _ => Projection.From((_, _) => throw new InvalidOperationException("The shelf is on fire.")));
        builder.Services.AddProjection(Subjects.Exact(cellar), _ => Projection.From((_, _) => throw new InvalidOperationException("The cellar is flooded.")));
        using var host = builder.Build();

        await host.StartAsync(TestContext.Current.CancellationToken);
        var runs = host.Services.GetRequiredService<ProjectionRuns>();
        await Task.WhenAll(runs.Select(run => run.Completion)).WaitAsync(Patience, TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        Assert.All(runs, run => Assert.True(run.Completion.IsFaulted));

        var thrown = await StopFailedAsync(host);

#if NET11_0_OR_GREATER
        var exception = Assert.IsType<AggregateException>(thrown);
        Assert.StartsWith("Several projections failed, so the application stopped. (", exception.Message);
        Assert.Equal(
            ["The shelf is on fire.", "The cellar is flooded."],
            exception.InnerExceptions.Select(inner => Assert.IsType<ProjectionFailedException>(inner).InnerException?.Message));
#else
        Assert.Null(thrown);
#endif
    }

    // A run that ends because the application stops has no failure. Stopping waits until that is
    // clear, so the application would have been told to stop by the time it is done.
    [Fact]
    public async Task DoesNotStopTheApplicationForProjectionsThatStopWithIt()
    {
        var subject = UniqueNames.Subject("projection-hosting");
        await WriteAsync(subject, new BookAcquired("2001"));
        var builder = Builder();
        builder.Services.AddFakeLogging();
        builder.Services.AddProjection(Subjects.Exact(subject), _ => new Collecting());
        using var host = builder.Build();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        await host.StartAsync(TestContext.Current.CancellationToken);
        await ProjectionRun.WaitCaughtUpAsync(host.Services.GetRequiredService<ProjectionRuns>(), TestContext.Current.CancellationToken).WaitAsync(Patience, TestContext.Current.CancellationToken);

        await Assert.Single(host.Services.GetServices<IHostedService>()).StopAsync(TestContext.Current.CancellationToken);

        Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);

        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    // Stops a host whose projection has failed. On .NET 11, the host throws the failure of a
    // BackgroundService once it has stopped, and so it does for a projection, while on .NET 10, it
    // throws neither, so the failure is only returned on .NET 11.
    private static async Task<Exception?> StopFailedAsync(IHost host)
    {
#if NET11_0_OR_GREATER
        return await Assert.ThrowsAnyAsync<Exception>(() => host.StopAsync(TestContext.Current.CancellationToken));
#else
        await host.StopAsync(TestContext.Current.CancellationToken);

        return null;
#endif
    }

    private HostApplicationBuilder Builder()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EventSourcingDb:BaseUrl"] = database.BaseUrl.ToString(),
            ["EventSourcingDb:ApiToken"] = database.ApiToken,
            ["ArchitectureKit:Source"] = Source,
        });
        builder.Services.AddEventSourcingDb(builder.Configuration);
        builder.Services.AddArchitectureKit(builder.Configuration);

        return builder;
    }

    private async Task<string[]> WriteAsync(string subject, params IEvent[] events)
    {
        var written = await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

        return [.. written.Select(@event => @event.Id)];
    }

    private sealed class Collecting : IProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }
    }

    private sealed class ResumableCollecting(string? checkpoint = null) : IResumableProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        private readonly ConcurrentQueue<string> _saved = new();

        private string? _checkpoint = checkpoint;

        public IReadOnlyList<string> Applied => [.. _applied];

        public IReadOnlyList<string> Saved => [.. _saved];

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Volatile.Read(ref _checkpoint));

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            _saved.Enqueue(eventId);
            Volatile.Write(ref _checkpoint, eventId);

            return Task.CompletedTask;
        }
    }

    // Applies the events of a batch to a list of its own, and adds them to the applied ones only
    // once the batch is committed, as a database would.
    private sealed class TransactionalCollecting : ITransactionalProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        private readonly ConcurrentQueue<string> _commits = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public IReadOnlyList<string> Commits => [.. _commits];

        public int BatchSize { get; init; } = 1;

        public int CatchUpBatchSize => BatchSize;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(_commits.LastOrDefault());

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ITransaction>(new Transaction(this));

        private sealed class Transaction(TransactionalCollecting owner) : ITransaction
        {
            private readonly List<string> _applied = [];

            public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
            {
                _applied.Add(@event.Id);

                return Task.CompletedTask;
            }

            public Task CommitAsync(string lastEventId, CancellationToken cancellationToken)
            {
                foreach (var eventId in _applied)
                {
                    owner._applied.Enqueue(eventId);
                }

                owner._commits.Enqueue(lastEventId);

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        }
    }

    private sealed class Journal
    {
        private readonly ConcurrentQueue<string> _applied = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public void Add(string eventId) => _applied.Enqueue(eventId);
    }

    private sealed class JournalingProjection(Journal journal) : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            journal.Add(@event.Id);

            return Task.CompletedTask;
        }
    }

    private sealed class Disposals
    {
        private readonly ConcurrentQueue<string> _disposed = new();

        private readonly TaskCompletionSource _firstDisposal = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<string> Disposed => [.. _disposed];

        public Task FirstDisposal => _firstDisposal.Task;

        public void Add(string disposal)
        {
            _disposed.Enqueue(disposal);
            _firstDisposal.TrySetResult();
        }
    }

    private sealed class DisposableProjection(Disposals disposals) : IProjection, IDisposable
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose() => disposals.Add($"{nameof(DisposableProjection)}.{nameof(Dispose)}");
    }

    private sealed class AsyncDisposableResumable(Disposals disposals) : IResumableProjection, IAsyncDisposable
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            disposals.Add($"{nameof(AsyncDisposableResumable)}.{nameof(DisposeAsync)}");

            return ValueTask.CompletedTask;
        }
    }

    // Disposable both ways, as a class that holds resources of both kinds may be, so that it shows
    // which way it is disposed of.
    private sealed class DoublyDisposableTransactional(Disposals disposals) : ITransactionalProjection, IAsyncDisposable, IDisposable
    {
        private readonly TransactionalCollecting _collecting = new();

        public int CatchUpBatchSize => _collecting.CatchUpBatchSize;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => _collecting.GetCheckpointAsync(cancellationToken);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => _collecting.BeginAsync(cancellationToken);

        public ValueTask DisposeAsync()
        {
            disposals.Add($"{nameof(DoublyDisposableTransactional)}.{nameof(DisposeAsync)}");

            return ValueTask.CompletedTask;
        }

        public void Dispose() => disposals.Add($"{nameof(DoublyDisposableTransactional)}.{nameof(Dispose)}");
    }

    // Tells when it is created, so that a test can tell whether every one that was created was
    // disposed of as well.
    // A plain and a resumable projection whose types are not transactional, but that the container
    // may hold as an instance of a derived type that is.
    private class PlainProjection : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TransactionalPlainProjection : PlainProjection, ITransactionalProjection
    {
        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private class ResumableProjection : IResumableProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class TransactionalResumableProjection : ResumableProjection, ITransactionalProjection
    {
        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class DisposableTransactionalAsWell : IResumableProjection, ITransactionalProjection, IDisposable
    {
        private readonly Disposals _disposals;

        public DisposableTransactionalAsWell(Disposals disposals)
        {
            _disposals = disposals;
            _disposals.Add($"{nameof(DisposableTransactionalAsWell)}.Created");
        }

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Dispose() => _disposals.Add($"{nameof(DisposableTransactionalAsWell)}.{nameof(Dispose)}");
    }

    // Fails asynchronously, since a Dispose that throws is what the analyzers forbid.
    private sealed class FailingToGetTheCheckpointProjection(Exception failure) : IResumableProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromException<string?>(failure);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class CanceledWhileDisposedProjection(OperationCanceledException failure) : IProjection, IAsyncDisposable
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.FromException(failure);
    }

    private sealed class FailingToDisposeProjection(InvalidOperationException failure) : IProjection, IAsyncDisposable
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.FromException(failure);
    }

    private sealed class Gate
    {
        public TaskCompletionSource IsApplying { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Opening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // Ignores its token, as a projection may, so that its run goes on after the application should
    // no longer stop gracefully.
    private sealed class GatedProjection(Gate gate, Disposals disposals) : IProjection, IDisposable
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            gate.IsApplying.TrySetResult();

            return gate.Opening.Task;
        }

        public void Dispose() => disposals.Add($"{nameof(GatedProjection)}.{nameof(Dispose)}");
    }

    public sealed record BookAcquired(string Title) : IEvent<BookAcquired>
    {
        public static string EventType => "io.architecturekit.test.projection-hosting.book-acquired";
    }

    public sealed record BookBorrowed(string Reader) : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.projection-hosting.book-borrowed";
    }
}
