using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class TrackingTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    [Fact]
    public async Task RecordsEveryEvent()
    {
        var view = View();
        var applied = 0;
        var projection = Projection.Tracking(
            Projection.From((_, _) =>
            {
                applied++;

                return Task.CompletedTask;
            }),
            view);

        await projection.ProjectAsync(Stored.Event("/counter/a", "0", new Incremented(1)), Stored.Event("/counter/a", "1", new Incremented(1)));

        Assert.Equal(2, applied);
        Assert.Equal("1", await RevisionOfAsync(view));
    }

    // This is the whole reason for tracking: a projection skips what does not concern it, but a
    // reader may be waiting for exactly that event.
    [Fact]
    public async Task AlsoRecordsWhatTheProjectionIgnores()
    {
        var view = View();
        var projection = Projection.Tracking(Ignoring(), view);

        await projection.ProjectAsync(Stored.Event("/somewhere/else", "42", new Incremented(1)));

        Assert.Equal("42", await RevisionOfAsync(view));
    }

    [Fact]
    public async Task RecordsEveryEventInEveryView()
    {
        InMemoryView<string, string>[] views = [View(), View(), View()];
        var projection = Projection.Tracking(Ignoring(), views);

        await projection.ProjectAsync(Stored.Event("/counter/a", "3", new Incremented(1)), Stored.Event("/counter/b", "4", new Incremented(1)));

        foreach (var view in views)
        {
            Assert.Equal("4", await RevisionOfAsync(view));
        }
    }

    [Fact]
    public void RefusesToTrackWithoutAView()
    {
        var exception = Assert.Throws<ArgumentException>(() => Projection.Tracking(Ignoring()));

        Assert.Equal("views", exception.ParamName);
        Assert.StartsWith("Tracking needs at least one view to record the events in.", exception.Message, StringComparison.Ordinal);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesToTrackANullProjection()
    {
        Assert.Equal("projection", Assert.Throws<ArgumentNullException>(() => Projection.Tracking((IProjection)null!, View())).ParamName);
        Assert.Equal("projection", Assert.Throws<ArgumentNullException>(() => Projection.Tracking((IResumableProjection)null!, View())).ParamName);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNullForTheViews()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => Projection.Tracking(Ignoring(), (IRevisionSink[])null!));

        Assert.Equal("views", exception.ParamName);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RefusesToTrackIntoANullView(int index)
    {
        IRevisionSink[] views = index == 0 ? [null!] : [View(), null!];

        var exception = Assert.Throws<ArgumentException>(() => Projection.Tracking(Ignoring(), views));

        Assert.Equal("views", exception.ParamName);
        Assert.StartsWith($"The view at index {index} is null.", exception.Message, StringComparison.Ordinal);
    }

    // Neither a projection that is a struct nor a view of its own may stand in the way.
    [Fact]
    public async Task TracksAProjectionThatIsAStructIntoAViewOfItsOwn()
    {
        var sink = new RecordingSink();
        var projection = Projection.Tracking(new Applying(), sink);

        await projection.ProjectAsync(Stored.Event("/counter/a", "5", new Incremented(1)));

        Assert.Equal(["5"], sink.Seen);
    }

    [Fact]
    public async Task DoesNotRecordAFailedEvent()
    {
        var view = View();
        var failure = new InvalidOperationException("Could not apply.");
        var projection = Projection.Tracking(Projection.From((_, _) => throw failure), view);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            projection.ApplyAsync(Stored.Event("/counter/a", "7", new Incremented(1)), TestContext.Current.CancellationToken));

        Assert.Same(failure, exception);
        Assert.Null(await RevisionOfAsync(view));
    }

    [Fact]
    public void KeepsAProjectionThatIsRebuiltAsItIs()
    {
        Assert.IsNotAssignableFrom<IResumableProjection>(Projection.Tracking(Ignoring(), View()));
    }

    // A wrapper that dropped the checkpoint would silently turn the projection into one that is
    // rebuilt on every start, and one that dropped the batch size would write the checkpoint more
    // often.
    [Fact]
    public async Task KeepsAResumableProjectionResumable()
    {
        var target = new ResumableCollecting { Checkpoint = "7", CatchUpBatchSize = 500 };

        var projection = Projection.Tracking(target, View());

        Assert.Equal("7", await projection.GetCheckpointAsync(TestContext.Current.CancellationToken));
        await projection.SaveCheckpointAsync("8", TestContext.Current.CancellationToken);
        Assert.Equal("8", target.Checkpoint);
        Assert.Equal(500, projection.CatchUpBatchSize);
    }

    // Tracking would apply the events outside of the transactions of the projection.
    [Fact]
    public void RefusesAProjectionThatIsTransactionalAsWell()
    {
        const string Message = "The projection is transactional as well, and tracking it would apply its events outside of its transactions, so let it record the revision within its transactions instead.";

        var exception = Assert.Throws<ArgumentException>(() => Projection.Tracking(new TransactionalWithApply(), View()));
        Assert.Equal("projection", exception.ParamName);
        Assert.StartsWith(Message, exception.Message, StringComparison.Ordinal);

        exception = Assert.Throws<ArgumentException>(() => Projection.Tracking(new TransactionalWithCheckpoint(), View()));
        Assert.Equal("projection", exception.ParamName);
        Assert.StartsWith(Message, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResumesFromTheCheckpoint()
    {
        var subject = UniqueNames.Subject("tracking");
        await WriteAsync(subject, new Incremented(1), new Incremented(2), new Incremented(3));
        var view = View();
        var target = new ResumableCollecting();

        await Store().CatchUpResumableProjectionAsync(Subjects.Exact(subject), Projection.Tracking(target, view), TestContext.Current.CancellationToken);

        Assert.NotNull(target.Checkpoint);
        Assert.Equal(target.Checkpoint, await RevisionOfAsync(view));
    }

    private static InMemoryView<string, string> View() => new(item => item);

    private static Task<string?> RevisionOfAsync(InMemoryView<string, string> view) => view.GetRevisionAsync(TestContext.Current.CancellationToken);

    private static IProjection Ignoring() => Projection.From((_, _) => Task.CompletedTask);

    private Store Store() => new(database.Client, Source);

    private async Task WriteAsync(string subject, params IEvent[] events) =>
        await database.Client.WriteEventsAsync(
            events.Select(@event => new EventCandidate(Source, subject, EventTypes.Of(@event), JsonSerializer.SerializeToElement(@event, @event.GetType(), JsonFormat.Options))),
            token: TestContext.Current.CancellationToken);

    private readonly struct Applying : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingSink : IRevisionSink
    {
        public List<string> Seen { get; } = [];

        void IRevisionSink.Seen(string eventId) => Seen.Add(eventId);
    }

    private sealed class ResumableCollecting : IResumableProjection
    {
        public string? Checkpoint { get; set; }

        public int CatchUpBatchSize { get; init; } = 1;

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Checkpoint);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            Checkpoint = eventId;

            return Task.CompletedTask;
        }
    }

    private sealed class TransactionalWithApply : IProjection, ITransactionalProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class TransactionalWithCheckpoint : IResumableProjection, ITransactionalProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    public sealed record Incremented(int By) : IEvent<Incremented>
    {
        public static string EventType => "io.architecturekit.test.tracking.incremented";
    }
}
