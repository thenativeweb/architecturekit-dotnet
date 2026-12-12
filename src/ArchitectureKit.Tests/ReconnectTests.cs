using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Xunit;

namespace ArchitectureKit.Tests;

// The runs wait by a SteppedTime, so that their delays take no time, and a test sees how long they
// waited. A test that is about the delays stops the run from within the observer, after as many
// reconnects as it looks at, so that the run does not go on reconnecting meanwhile.
public class ReconnectTests
{
    private const string Source = "https://architecturekit.test";

    private static readonly Subjects Books = Subjects.Exact("/books");

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Initial = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan Max = TimeSpan.FromSeconds(4);

    [Fact]
    public async Task ReconnectsAfterTheStreamBreaksOffAndAppliesEveryEventOnce()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 3) { CutOffAfter = observation => observation == 1 ? TimeSpan.Zero : null };
        var reconnects = new Reconnects(cancellation) { OnReconnect = count => AddOnFirst(count, library) };
        var projection = new Collecting();

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, projection, cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => projection.Applied.Count == 4);
        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        // Catching up again must not apply the events from before the reconnect a second time,
        // although a projection that is rebuilt keeps no checkpoint.
        Assert.Equal(["0", "1", "2", "3"], projection.Applied);

        var error = Assert.IsType<TransientException>(Assert.Single(reconnects.All).Error);
        Assert.Equal("Reading the subject '/books' failed.", error.Message);
        Assert.NotNull(DatabaseFailures.Find<HttpIOException>(error));
    }

    // Saving the checkpoint fails every time, so the second attempt has nothing but the events it
    // has applied to go on from.
    [Fact]
    public async Task ResumesAfterTheLastEventItHasAppliedRatherThanFromTheCheckpointItHasSaved()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 3);
        var reconnects = new Reconnects(cancellation, stopAfter: 2) { OnReconnect = count => AddOnFirst(count, library) };
        var projection = new ResumableCollecting { BatchSize = 100, IsSavingRefused = true };

        var run = StoreFor(library.CreateClient(), time, reconnects).StartResumableProjection(Books, projection, cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["0", "1", "2", "3"], projection.Applied);
    }

    [Fact]
    public async Task TellsTheObserverWhichProjectionReadsAgainWhyHowLongItWaitsAndTheHowManythTime()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 1) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 1);

        var run = StoreFor(library.CreateClient(), time, reconnects)
            .StartProjection(Books, new Collecting(), new ProjectionOptions { Name = "catalog" }, cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var reconnect = Assert.Single(reconnects.All);
        Assert.Equal("catalog", reconnect.Projection);
        Assert.Equal("/books", reconnect.Subject);
        Assert.IsType<TransientException>(reconnect.Error);
        Assert.Equal(Initial, reconnect.Delay);
        Assert.Equal(1, reconnect.Attempt);
    }

    [Fact]
    public async Task ReportsAProjectionWithoutANameByItsSubject()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 1);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var reconnect = Assert.Single(reconnects.All);
        Assert.Null(reconnect.Projection);
        Assert.Equal("/books", reconnect.Subject);
    }

    // A proxy may keep the connection open, but pass nothing on anymore, not even the heartbeats of
    // the database, so the client ends the stream once nothing has arrived for its stall timeout,
    // which is short here, since the client measures it in real time.
    [Fact]
    public async Task ReconnectsWhenTheConnectionStalls()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time);
        var reconnects = new Reconnects(cancellation, stopAfter: 1);
        var client = library.CreateClient(new ClientOptions { StallTimeout = TimeSpan.FromMilliseconds(200) });

        var run = StoreFor(client, time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var error = Assert.IsType<TransientException>(Assert.Single(reconnects.All).Error);
        Assert.NotNull(DatabaseFailures.Find<ConnectionStalledException>(error));
    }

    // The database never ends an observation, so one that ends as if it were done has broken off
    // as well, as when a proxy in front of the database ends it.
    [Fact]
    public async Task ReconnectsAfterTheStreamEnds()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { EndsObservations = true };
        var reconnects = new Reconnects(cancellation, stopAfter: 1);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var error = Assert.IsType<TransientException>(Assert.Single(reconnects.All).Error);
        Assert.Equal("Reading the subject '/books' failed, since the stream of events ended.", error.Message);
    }

    [Fact]
    public async Task DoublesTheDelayUpToTheMaximumIfTheStreamBreaksOffRightAfterTheProjectionHasCaughtUp()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 4);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([Initial, 2 * Initial, Max, Max], reconnects.All.Select(reconnect => reconnect.Delay));
        Assert.Equal([1, 2, 3, 4], reconnects.All.Select(reconnect => reconnect.Attempt));
    }

    [Fact]
    public async Task DoublesTheDelayIfTheDatabaseFailsBeforeTheProjectionHasCaughtUp()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var database = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "starting up"));
        var reconnects = new Reconnects(cancellation, stopAfter: 4);

        var run = StoreFor(database.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([Initial, 2 * Initial, Max, Max], reconnects.All.Select(reconnect => reconnect.Delay));
        Assert.Equal([1, 2, 3, 4], reconnects.All.Select(reconnect => reconnect.Attempt));
    }

    // What counts is how long the projection followed the stream, not how long the whole attempt
    // took.
    [Fact]
    public async Task DoublesTheDelayIfTheStreamBreaksOffRightAfterACatchUpThatTookLongerThanTheDelay()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero, ReadingTakes = 2 * Max };
        var reconnects = new Reconnects(cancellation, stopAfter: 3);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([Initial, 2 * Initial, Max], reconnects.All.Select(reconnect => reconnect.Delay));
    }

    // A load balancer that limits how long a connection may last cuts the stream of a quiet
    // projection regularly, each time after it has been live for longer than the initial delay.
    [Fact]
    public async Task StartsOverWithTheInitialDelayAfterFollowingTheStreamForLongerThanTheInitialDelayEvenIfNoEventArrived()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => 3 * Initial };
        var reconnects = new Reconnects(cancellation, stopAfter: 4);

        var run = StoreFor(library.CreateClient(), time, reconnects, max: TimeSpan.FromSeconds(10))
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.All(reconnects.All, reconnect => Assert.Equal(Initial, reconnect.Delay));
        Assert.All(reconnects.All, reconnect => Assert.Equal(1, reconnect.Attempt));
    }

    // After an outage, the first streams break off right away, so the delay grows to the maximum.
    // Then a load balancer cuts every stream after it has been live for longer than the initial
    // delay, but not as long as the delay has grown to, and no event arrives in between.
    [Fact]
    public async Task StartsOverWithTheInitialDelayAfterFollowingTheStreamForLongerThanTheInitialDelayAlthoughTheDelayHasGrownToTheMaximum()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = observation => observation <= 4 ? TimeSpan.Zero : 3 * Initial };
        var reconnects = new Reconnects(cancellation, stopAfter: 6);

        var run = StoreFor(library.CreateClient(), time, reconnects, max: 8 * Initial)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var all = reconnects.All;
        Assert.Equal(8 * Initial, all[3].Delay);
        Assert.Equal(4, all[3].Attempt);
        Assert.All(all.Skip(4), reconnect => Assert.Equal(Initial, reconnect.Delay));
        Assert.All(all.Skip(4), reconnect => Assert.Equal(1, reconnect.Attempt));
    }

    // The stream stays live for a moment, as when a database fails shortly after the projection
    // has caught up, but not as long as the initial delay.
    [Fact]
    public async Task DoublesTheDelayIfTheStreamBreaksOffAfterTheProjectionHasFollowedItForLessThanTheInitialDelay()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => Initial };
        var reconnects = new Reconnects(cancellation, stopAfter: 3);

        var run = StoreFor(library.CreateClient(), time, reconnects, initial: 5 * Initial, max: 10 * Initial)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([5 * Initial, 10 * Initial, 10 * Initial], reconnects.All.Select(reconnect => reconnect.Delay));
        Assert.Equal([1, 2, 3], reconnects.All.Select(reconnect => reconnect.Attempt));
    }

    // The longest delay the store accepts is the longest that .NET waits for, and doubling it must
    // not go beyond it, let alone overflow.
    [Fact]
    public async Task WaitsAsLongAsTheLongestDelayTheStoreAccepts()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 2);
        var longest = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

        var run = StoreFor(library.CreateClient(), time, reconnects, initial: longest, max: longest)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal([longest, longest], reconnects.All.Select(reconnect => reconnect.Delay));
    }

    // The event is stored while the run waits for the third time, so that the next attempt applies
    // it, and the attempt after that starts over.
    [Fact]
    public async Task StartsOverWithTheInitialDelayAfterProgress()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 4)
        {
            OnReconnect = count =>
            {
                if (count == 3)
                {
                    library.Add();
                }
            },
        };
        var projection = new Collecting();

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, projection, cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["0"], projection.Applied);
        Assert.Equal([Initial, 2 * Initial, Max, Initial], reconnects.All.Select(reconnect => reconnect.Delay));
        Assert.Equal([1, 2, 3, 1], reconnects.All.Select(reconnect => reconnect.Attempt));
    }

    [Fact]
    public async Task RetriesAnUnreachableDatabase()
    {
        using var cancellation = Cancellation();
        var reconnects = new Reconnects(cancellation, stopAfter: 2);

        var run = StoreFor(new UnreachableDatabase().CreateClient(), new SteppedTime(), reconnects)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.All(reconnects.All, reconnect => Assert.IsType<TransientException>(reconnect.Error));
    }

    [Fact]
    public async Task RetriesADatabaseThatIsUnableToAnswerForNow()
    {
        using var cancellation = Cancellation();
        var database = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.ServiceUnavailable, "shutting down"));
        var reconnects = new Reconnects(cancellation, stopAfter: 2);

        var run = StoreFor(database.CreateClient(), new SteppedTime(), reconnects)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.All(reconnects.All, reconnect => Assert.IsType<TransientException>(reconnect.Error));
    }

    [Fact]
    public async Task EndsWhenTheDatabaseRejectsTheApiToken()
    {
        using var cancellation = Cancellation();
        var database = new FakeDatabase(_ => FakeDatabase.Status(HttpStatusCode.Unauthorized, "unauthorized"));
        var reconnects = new Reconnects(cancellation);

        var run = StoreFor(database.CreateClient(), new SteppedTime(), reconnects)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Equal("Reading the subject '/books' failed, since the database rejected the API token.", exception.Message);
        Assert.Empty(reconnects.All);
    }

    [Fact]
    public async Task EndsOnAFailureThatTryingAgainWillNotFix()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 1) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation);
        var failure = new InvalidOperationException("The shelf is on fire.");

        var run = StoreFor(library.CreateClient(), time, reconnects)
            .StartProjection(Books, new Collecting(_ => failure), cancellationToken: cancellation.Token);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        Assert.Same(failure, exception.InnerException);
        Assert.Empty(reconnects.All);
    }

    // The kit makes a failing upcaster a permanent failure, as reading the same event does, so
    // what the upcaster failed with no longer tells whether trying again may help. The run stops
    // after the first reconnect, if there is one, so that the test fails quickly otherwise.
    [Fact]
    public async Task EndsOnAPermanentFailureOfTheKitThatHoldsATransientOne()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 1);
        var reconnects = new Reconnects(cancellation, stopAfter: 1);
        var projection = new TypedProjection()
            .UpcastWith(new Upcasters().Upcast(Library.EventType, _ => throw new TransientException("The lookup service is unavailable.")));

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, projection, cancellationToken: cancellation.Token);

        var exception = await Assert.ThrowsAsync<ProjectionFailedException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken));
        var upcasting = Assert.IsType<PermanentException>(exception.InnerException);
        Assert.Equal("The lookup service is unavailable.", Assert.IsType<TransientException>(upcasting.InnerException).Message);
        Assert.Empty(reconnects.All);
        Assert.Equal(Phase.Stopped, run.Status.Phase);
    }

    // A projection whose target is unavailable for a moment, such as one that publishes the
    // events, fails with a TransientException, which is tried again until it succeeds, and no
    // event is skipped or applied twice on the way.
    [Fact]
    public async Task RetriesAFailureOfApplyingAnEventThatIsTransient()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 3);
        var reconnects = new Reconnects(cancellation);
        var failuresLeft = 2;
        var projection = new Collecting(eventId =>
            eventId == "1" && Interlocked.Decrement(ref failuresLeft) >= 0 ? new TransientException("The target is unavailable.") : null);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, projection, cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => projection.Applied.Count == 3);
        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["0", "1", "2"], projection.Applied);
        Assert.Equal(2, reconnects.All.Count);
        Assert.All(reconnects.All, reconnect =>
        {
            var error = Assert.IsType<ProjectionFailedException>(reconnect.Error);
            Assert.Equal("1", error.EventId);
            Assert.Equal("The target is unavailable.", Assert.IsType<TransientException>(error.InnerException).Message);
        });
    }

    // The events of the batch before the one that fails are applied, but their checkpoint is not
    // saved yet, so reading again goes on after them rather than from the checkpoint, and no event
    // is applied twice.
    [Fact]
    public async Task AppliesNoEventTwiceWhenATransientFailureOfApplyingCutsABatchShort()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time, count: 10);
        var reconnects = new Reconnects(cancellation);
        var failuresLeft = 2;
        var projection = new ResumableCollecting
        {
            BatchSize = 100,
            FailOn = eventId => eventId == "5" && Interlocked.Decrement(ref failuresLeft) >= 0 ? new TransientException("The target is unavailable.") : null,
        };

        var run = StoreFor(library.CreateClient(), time, reconnects).StartResumableProjection(Books, projection, cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(async () => await projection.GetCheckpointAsync(TestContext.Current.CancellationToken) == "9");
        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal(["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"], projection.Applied);
        Assert.Equal(2, reconnects.All.Count);
    }

    [Fact]
    public async Task EndsTheRunWhenTheObserverThrows()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var failure = new InvalidOperationException("The observer is broken.");
        var store = new Store(library.CreateClient(), Source, new StoreOptions { ReconnectObserver = _ => throw failure }) { Time = time };

        var run = store.StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken)));
    }

    // No timer fires, so the run stays in the disruption until the test ends it.
    [Fact]
    public async Task ReportsADisruption()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime { TimersToFire = 0 };
        var library = new Library(time, count: 1) { CutOffAfter = observation => observation == 1 ? TimeSpan.Zero : null };
        var reconnects = new Reconnects(cancellation);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => reconnects.All.Count == 1);

        var status = run.Status;
        Assert.Equal(Phase.Reconnecting, status.Phase);
        Assert.Equal(time.GetUtcNow(), status.Since);
        Assert.IsType<TransientException>(status.Error);
        Assert.Equal(1, status.Attempts);
        Assert.Equal("0", status.Revision);

        // Having caught up once, the run does not take it back.
        Assert.True(status.HasCaughtUp);
        Assert.True(run.CaughtUp.IsCompletedSuccessfully);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task IsLiveAgainAfterADisruption()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = observation => observation == 1 ? TimeSpan.Zero : null };
        var reconnects = new Reconnects(cancellation);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => reconnects.All.Count == 1 && run.Status.Phase == Phase.Live);

        Assert.Equal(0, run.Status.Attempts);
        Assert.Null(run.Status.Error);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    // The stream breaks off right after every catch-up, so every attempt is the first of a
    // disruption of its own, while the observer counts on. The fourth delay never ends.
    [Fact]
    public async Task StartsTheAttemptsOverWheneverTheRunHasCaughtUpUnlikeTheObserver()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime { TimersToFire = 3 };
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation);

        var run = StoreFor(library.CreateClient(), time, reconnects).StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => reconnects.All.Count == 4);

        Assert.Equal(4, reconnects.All[3].Attempt);
        Assert.Equal(1, run.Status.Attempts);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    // The third delay never ends, after the first two have moved the clock on.
    [Fact]
    public async Task KeepsTheBeginningOfADisruption()
    {
        using var cancellation = Cancellation();
        var started = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        var time = new SteppedTime(started) { TimersToFire = 2 };
        var reconnects = new Reconnects(cancellation);

        var run = StoreFor(new UnreachableDatabase().CreateClient(), time, reconnects)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await Eventually.HoldsAsync(() => reconnects.All.Count == 3);

        var status = run.Status;
        Assert.Equal(Phase.Reconnecting, status.Phase);
        Assert.Equal(started, status.Since);
        Assert.Equal(started + Initial + 2 * Initial, time.GetUtcNow());
        Assert.Equal(3, status.Attempts);
        Assert.IsType<TransientException>(status.Error);
        Assert.False(status.HasCaughtUp);
        Assert.False(run.CaughtUp.IsCompleted);

        await cancellation.CancelAsync();
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task LogsEveryReconnectAsAWarningWithItsFailure()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 2);
        var logger = new FakeLogger<Store>();

        var named = StoreFor(library.CreateClient(), time, reconnects, logger: logger)
            .StartProjection(Books, new Collecting(), new ProjectionOptions { Name = "catalog" }, cancellation.Token);
        await named.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        var records = logger.Collector.GetSnapshot();
        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Equal(LogLevel.Warning, record.Level));
        Assert.Equal(reconnects.All.Select(reconnect => reconnect.Error), records.Select(record => record.Exception));
        Assert.Equal("The projection 'catalog' of the subject '/books' reads again in 00:00:01, attempt 1.", records[0].Message);
        Assert.Equal("The projection 'catalog' of the subject '/books' reads again in 00:00:02, attempt 2.", records[1].Message);
    }

    [Fact]
    public async Task LogsAReconnectOfAProjectionWithoutANameByItsSubject()
    {
        using var cancellation = Cancellation();
        var time = new SteppedTime();
        var library = new Library(time) { CutOffAfter = _ => TimeSpan.Zero };
        var reconnects = new Reconnects(cancellation, stopAfter: 1);
        var logger = new FakeLogger<Store>();

        var run = StoreFor(library.CreateClient(), time, reconnects, logger: logger)
            .StartProjection(Books, new Collecting(), cancellationToken: cancellation.Token);
        await run.Completion.WaitAsync(Patience, TestContext.Current.CancellationToken);

        Assert.Equal("The projection of the subject '/books' reads again in 00:00:01, attempt 1.", logger.LatestRecord.Message);
    }

    // Stores one more event while the run waits for the first time, so that only the next attempt
    // finds it.
    private static void AddOnFirst(int count, Library library)
    {
        if (count == 1)
        {
            library.Add();
        }
    }

    private static CancellationTokenSource Cancellation() =>
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

    private static Store StoreFor(IClient client, SteppedTime time, Reconnects reconnects, TimeSpan? initial = null, TimeSpan? max = null, ILogger<Store>? logger = null)
    {
        var options = new StoreOptions
        {
            InitialReconnectDelay = initial ?? Initial,
            MaxReconnectDelay = max ?? Max,
            ReconnectObserver = reconnects.Observe,
        };

        return new Store(client, Source, options, logger) { Time = time };
    }

    // Stands in for a database that holds events of the subject /books, with the IDs 0, 1, and so
    // on. It answers a read with the events after its lower bound, which takes as long as
    // ReadingTakes tells by the clock. It answers an observation with the events after its lower
    // bound, and then keeps the stream open, unless CutOffAfter tells, for the how-manyth
    // observation, counted from one, after how long by the clock it breaks off, or
    // EndsObservations tells it to end every one as if it were done.
    private sealed class Library
    {
        public const string EventType = "io.architecturekit.test.reconnect.book-borrowed";

        private readonly SteppedTime _time;

        private readonly FakeDatabase _database;

        private int _count;

        private int _observations;

        public Library(SteppedTime time, int count = 0)
        {
            _time = time;
            _count = count;
            _database = new FakeDatabase(Respond);
        }

        public Func<int, TimeSpan?> CutOffAfter { get; init; } = _ => null;

        public bool EndsObservations { get; init; }

        public TimeSpan ReadingTakes { get; init; }

        public void Add() => Interlocked.Increment(ref _count);

        public IClient CreateClient(ClientOptions? options = null) => _database.CreateClient(options);

        private HttpResponseMessage Respond(FakeRequest request)
        {
            var events = EventsAfter(LowerBoundOf(request.Body));

            switch (request.Path)
            {
                case FakeDatabase.ReadEventsPath:
                    _time.Advance(ReadingTakes);

                    return FakeDatabase.Events(events);
                case FakeDatabase.ObserveEventsPath:
                    var observation = Interlocked.Increment(ref _observations);
                    if (EndsObservations)
                    {
                        return FakeDatabase.Events(events);
                    }

                    if (CutOffAfter(observation) is { } duration)
                    {
                        _time.Advance(duration);

                        return FakeDatabase.CutOff(events);
                    }

                    return FakeDatabase.Held(events);
                default:
                    throw new InvalidOperationException($"The library does not answer a request to {request.Path}.");
            }
        }

        private IEnumerable<string> EventsAfter(string? lowerBound)
        {
            var count = Volatile.Read(ref _count);
            var all = FakeDatabase.HashedEvents(Books.Subject, [.. Enumerable.Repeat((EventType, "{}"), count)]);
            var first = lowerBound is null ? 0 : int.Parse(lowerBound, System.Globalization.CultureInfo.InvariantCulture) + 1;

            return all.Skip(first);
        }

        private static string? LowerBoundOf(string? body)
        {
            using var document = JsonDocument.Parse(body ?? "{}");
            if (!document.RootElement.TryGetProperty("options", out var options) ||
                !options.TryGetProperty("lowerBound", out var lowerBound) ||
                lowerBound.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return lowerBound.GetProperty("id").GetString();
        }
    }

    // Records what the store reports before it reads again, calls OnReconnect with how many
    // reconnects there have been, and stops the run once there have been as many as stopAfter.
    private sealed class Reconnects(CancellationTokenSource cancellation, int stopAfter = int.MaxValue)
    {
        private readonly ConcurrentQueue<Reconnect> _all = new();

        public Action<int> OnReconnect { get; init; } = _ => { };

        public IReadOnlyList<Reconnect> All => [.. _all];

        public void Observe(Reconnect reconnect)
        {
            _all.Enqueue(reconnect);
            OnReconnect(_all.Count);

            if (_all.Count >= stopAfter)
            {
                cancellation.Cancel();
            }
        }
    }

    // Collects the IDs of the events it applies, and fails with what failOn returns for an event,
    // if it returns anything.
    private sealed class Collecting(Func<string, Exception?>? failOn = null) : IProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        public IReadOnlyList<string> Applied => [.. _applied];

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            if (failOn?.Invoke(@event.Id) is { } failure)
            {
                return Task.FromException(failure);
            }

            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }
    }

    // Collects the IDs of the events it applies, and fails with what FailOn returns for an event, if
    // it returns anything. It keeps its checkpoint in memory, unless IsSavingRefused tells it to
    // refuse to save one, which it does with a TransientException, as when the database of the
    // projection is unavailable for a moment.
    private sealed class ResumableCollecting : IResumableProjection
    {
        private readonly ConcurrentQueue<string> _applied = new();

        private string? _checkpoint;

        public IReadOnlyList<string> Applied => [.. _applied];

        public int BatchSize { get; init; } = 1;

        public Func<string, Exception?>? FailOn { get; init; }

        public bool IsSavingRefused { get; init; }

        public int CatchUpBatchSize => BatchSize;

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken)
        {
            if (FailOn?.Invoke(@event.Id) is { } failure)
            {
                return Task.FromException(failure);
            }

            _applied.Enqueue(@event.Id);

            return Task.CompletedTask;
        }

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Volatile.Read(ref _checkpoint));

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            if (IsSavingRefused)
            {
                return Task.FromException(new TransientException("The checkpoint store is unavailable."));
            }

            Volatile.Write(ref _checkpoint, eventId);

            return Task.CompletedTask;
        }
    }
}
