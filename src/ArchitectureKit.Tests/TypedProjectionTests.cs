using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class TypedProjectionTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string TraceParent = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";

    [Fact]
    public async Task HandsOverTheMetadataAndTheDecodedData()
    {
        var envelopes = new List<Envelope<Credited>>();
        var projection = new TypedProjection().On<Credited>(envelopes.Add);
        var stored = EventSourcingDbModelFactory.Event(
            id: "42",
            time: new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero),
            source: Source,
            subject: "/accounts/1",
            type: Credited.EventType,
            data: JsonSerializer.SerializeToElement(new { amount = 7, currency = "EUR" }),
            traceParent: TraceParent,
            traceState: "rojo=00f067aa0ba902b7");

        await projection.ApplyAsync(stored, TestContext.Current.CancellationToken);

        var envelope = Assert.Single(envelopes);
        Assert.Equal(
            new Envelope<Credited>
            {
                Id = "42",
                Part = 0,
                Time = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero),
                Source = Source,
                Subject = "/accounts/1",
                Type = Credited.EventType,
                TraceParent = TraceParent,
                TraceState = "rojo=00f067aa0ba902b7",
                Data = new Credited(7, "EUR"),
            },
            envelope);
    }

    [Fact]
    public async Task HandsEachEventToTheHandlerOfItsType()
    {
        var order = new List<string>();
        var projection = new TypedProjection()
            .On<Credited>(envelope => order.Add($"credited {envelope.Data.Amount}"))
            .On<Reset>(_ => order.Add("reset"));

        await ApplyAsync(
            projection,
            Stored.Event("/accounts/1", "0", new Credited(2, "EUR")),
            Stored.Event("/accounts/1", "1", new Reset()),
            Stored.Event("/accounts/1", "2", new Credited(5, "EUR")));

        Assert.Equal(["credited 2", "reset", "credited 5"], order);
    }

    // A projection usually reads far more events than it cares about, and does not even decode
    // the others.
    [Fact]
    public async Task SkipsEventsWithoutAHandler()
    {
        var amounts = new List<int>();
        var projection = new TypedProjection().On<Credited>(envelope => amounts.Add(envelope.Data.Amount));

        await ApplyAsync(
            projection,
            Stored.Event("/accounts/1", "0", "io.architecturekit.test.typed-projection.unheard-of", new JsonObject { ["amount"] = "not a number" }),
            Stored.Event("/accounts/1", "1", new Credited(1, "EUR")));

        Assert.Equal([1], amounts);
    }

    [Fact]
    public async Task FailsPermanentlyOnDataThatDoesNotMatch()
    {
        var projection = new TypedProjection().On<Credited>(_ => { });

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            ApplyAsync(projection, Stored.Event("/accounts/1", "0", Credited.EventType, new JsonObject { ["amount"] = "not a number" })));

        Assert.Equal($"The data of the event '0' of the type '{Credited.EventType}' cannot be read.", exception.Message);
        Assert.IsType<JsonException>(exception.InnerException, exactMatch: false);
    }

    // The ID of an envelope is the revision of the event, which a view compares.
    [Fact]
    public async Task FailsPermanentlyForAnEventWhoseIdIsNotARevision()
    {
        var projection = new TypedProjection().On<Credited>(_ => { });

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            ApplyAsync(projection, Stored.Event("/accounts/1", "abc", new Credited(1, "EUR"))));

        Assert.Equal("The event 'abc' on the subject '/accounts/1' has an ID that is not a revision.", exception.Message);
        Assert.Equal("abc", Assert.IsType<NotARevisionException>(exception.InnerException).Revision);
    }

    // The kit adds no category to the exception of a handler, which knows best what it means.
    [Fact]
    public async Task HandsOnTheExceptionOfAHandlerUnchanged()
    {
        var failure = new InvalidOperationException("The view is full.");
        var projection = new TypedProjection().On<Credited>(_ => throw failure);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(projection, Stored.Event("/accounts/1", "0", new Credited(1, "EUR"))));

        Assert.Same(failure, exception);
    }

    [Fact]
    public async Task HandsTheTokenToAnAsynchronousHandler()
    {
        using var cancellation = new CancellationTokenSource();
        CancellationToken handed = default;
        var projection = new TypedProjection().On<Credited>((_, cancellationToken) =>
        {
            handed = cancellationToken;

            return Task.CompletedTask;
        });

        await projection.ApplyAsync(Stored.Event("/accounts/1", "0", new Credited(1, "EUR")), cancellation.Token);

        Assert.Equal(cancellation.Token, handed);
    }

    // A lambda that returns a task without being asynchronous binds to the overload without a
    // token rather than the synchronous one, which would drop the task, so that the projection
    // went on before the handler is done, and lost what it throws.
    [Fact]
    public async Task AwaitsAHandlerThatReturnsATask()
    {
        var applied = new List<int>();
        var projection = new TypedProjection().On<Credited>(envelope => AddLaterAsync(applied, envelope.Data.Amount));

        await ApplyAsync(projection, Stored.Event("/accounts/1", "0", new Credited(1, "EUR")), Stored.Event("/accounts/1", "1", new Credited(2, "EUR")));

        Assert.Equal([1, 2], applied);
    }

    [Fact]
    public async Task AwaitsAnAsynchronousHandlerWithoutAToken()
    {
        var applied = new List<int>();
        var projection = new TypedProjection().On<Credited>(async envelope =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
            applied.Add(envelope.Data.Amount);
        });

        await ApplyAsync(projection, Stored.Event("/accounts/1", "0", new Credited(1, "EUR")));

        Assert.Equal([1], applied);
    }

    [Fact]
    public async Task HandsOnTheExceptionOfAHandlerThatReturnsATask()
    {
        var failure = new InvalidOperationException("The view is not reachable.");
        var projection = new TypedProjection().On<Credited>(_ => FailLaterAsync(failure));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(projection, Stored.Event("/accounts/1", "0", new Credited(1, "EUR"))));

        Assert.Same(failure, exception);
    }

    // An asynchronous lambda that is typed as an action, like an async void method, is one whose
    // task nobody waits for, so that a projection would go on before the handler is done, and lose
    // what it throws.
    [Fact]
    public void RefusesAnAsynchronousHandlerInTheSynchronousOverload()
    {
        Action<Envelope<Credited>> handle = async _ => await Task.Yield();

        var exception = Assert.Throws<ArgumentException>(() => new TypedProjection().On(handle));

        Assert.Equal("handle", exception.ParamName);
        Assert.StartsWith(
            $"The handler for the event type '{Credited.EventType}' is asynchronous, but this overload does not wait for it; make it return a task instead.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // Registering a type twice would silently replace a handler otherwise.
    [Fact]
    public void RefusesASecondHandlerForTheSameEventType()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new TypedProjection().On<Credited>(_ => { }).On<Credited>((_, _) => Task.CompletedTask));

        Assert.Equal($"The event type '{Credited.EventType}' already has a handler on this projection.", exception.Message);
    }

    [Fact]
    public async Task RunsTheUpcasters()
    {
        var envelopes = new List<Envelope<Credited>>();
        var projection = new TypedProjection().On<Credited>(envelopes.Add).UpcastWith(LedgerUpcasters());

        await ApplyAsync(
            projection,
            Stored.Event("/accounts/1", "0", CreditedV1, new JsonObject { ["amount"] = 10 }),
            Stored.Event("/accounts/1", "1", new Credited(1, "USD")));

        Assert.Equal([new Credited(10, "EUR"), new Credited(1, "USD")], envelopes.Select(envelope => envelope.Data));
        Assert.All(envelopes, envelope => Assert.Equal(Credited.EventType, envelope.Type));
    }

    // The parts share the ID of the stored event, so a view tells them apart by their part.
    [Fact]
    public async Task HandsOutEveryEventAnUpcasterProducesWithItsPart()
    {
        var envelopes = new List<Envelope<Credited>>();
        var projection = new TypedProjection()
            .On<Credited>(envelopes.Add)
            .UpcastWith(new Upcasters().Upcast(CreditedBatch, @event =>
            [
                @event with { Type = Credited.EventType, Data = new JsonObject { ["amount"] = 3, ["currency"] = "EUR" } },
                @event with { Type = Credited.EventType, Data = new JsonObject { ["amount"] = 4, ["currency"] = "EUR" } },
            ]));

        await ApplyAsync(projection, Stored.Event("/accounts/1", "7", CreditedBatch, new JsonObject()));

        Assert.Equal([("7", 0, 3), ("7", 1, 4)], envelopes.Select(envelope => (envelope.Id, envelope.Part, envelope.Data.Amount)));
    }

    [Fact]
    public async Task ReportsAFailingUpcasterAsPermanent()
    {
        var projection = new TypedProjection()
            .On<Credited>(_ => { })
            .UpcastWith(new Upcasters().Upcast(CreditedV1, _ => throw new InvalidOperationException("The amount is missing.")));

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            ApplyAsync(projection, Stored.Event("/accounts/1", "0", CreditedV1, new JsonObject())));

        Assert.Equal($"Upcasting the event type '{CreditedV1}' failed.", exception.Message);
    }

    [Fact]
    public async Task SeesWhatAStateWithTheSameUpcastersSees()
    {
        var upcasters = LedgerUpcasters();
        var state = new State<int>(0).Evolve<Credited>((total, credited) => total + credited.Amount).UpcastWith(upcasters);
        var total = 0;
        var projection = new TypedProjection().On<Credited>(envelope => total += envelope.Data.Amount).UpcastWith(upcasters);
        Event[] history =
        [
            Stored.Event("/accounts/1", "0", CreditedV1, new JsonObject { ["amount"] = 10 }),
            Stored.Event("/accounts/1", "1", new Credited(5, "CHF")),
        ];

        await ApplyAsync(projection, history);

        Assert.Equal(state.ReplayStored(history), total);
    }

    [Fact]
    public void RefusesASecondSetOfUpcasters()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new TypedProjection().UpcastWith(new Upcasters()).UpcastWith(new Upcasters()));

        Assert.Equal("This projection already has a set of upcasters.", exception.Message);
    }

    // A typed projection keeps no checkpoint, so a resumable one holds a typed projection and hands
    // the events on to it.
    [Fact]
    public async Task IsHeldByAResumableProjectionThatKeepsTheCheckpoint()
    {
        var events = FakeDatabase.HashedEvents("/accounts/1", (Credited.EventType, """{"amount":3,"currency":"EUR"}"""), (Credited.EventType, """{"amount":4,"currency":"EUR"}"""));
        var fakeDatabase = new FakeDatabase(_ => FakeDatabase.Events(events));
        var ledger = new Ledger();

        await new Store(fakeDatabase.CreateClient(), Source).CatchUpResumableProjectionAsync(Subjects.Exact("/accounts/1"), ledger, TestContext.Current.CancellationToken);

        Assert.Equal(7, ledger.Total);
        Assert.Equal("1", ledger.Checkpoint);
    }

    [Fact]
    public async Task CatchesUpWithTheEventsOfASubject()
    {
        var subject = UniqueNames.Subject("typed-projection");
        await database.Client.WriteEventsAsync(
            [
                new EventCandidate(Source, subject, Credited.EventType, JsonSerializer.SerializeToElement(new Credited(2, "EUR"), JsonFormat.Options)),
                new EventCandidate(Source, subject, Reset.EventType, JsonSerializer.SerializeToElement(new Reset(), JsonFormat.Options)),
                new EventCandidate(Source, subject, Credited.EventType, JsonSerializer.SerializeToElement(new Credited(5, "EUR"), JsonFormat.Options)),
            ],
            token: TestContext.Current.CancellationToken);
        var subjects = new List<string>();
        var total = 0;
        var projection = new TypedProjection().On<Credited>(envelope =>
        {
            total += envelope.Data.Amount;
            subjects.Add(envelope.Subject);
        });

        await new Store(database.Client, Source).CatchUpProjectionAsync(Subjects.Exact(subject), projection, TestContext.Current.CancellationToken);

        Assert.Equal(7, total);
        Assert.Equal([subject, subject], subjects);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => new TypedProjection().On((Action<Envelope<Credited>>)null!));
        Assert.Throws<ArgumentNullException>(() => new TypedProjection().On((Func<Envelope<Credited>, Task>)null!));
        Assert.Throws<ArgumentNullException>(() => new TypedProjection().On((Func<Envelope<Credited>, CancellationToken, Task>)null!));
        Assert.Throws<ArgumentNullException>(() => new TypedProjection().UpcastWith(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => new TypedProjection().ApplyAsync(null!, TestContext.Current.CancellationToken));
    }

    private const string CreditedV1 = "io.architecturekit.test.typed-projection.credited.v1";

    private const string CreditedBatch = "io.architecturekit.test.typed-projection.credited.batch";

    // Upcasts the first version of a credit, which had no currency, since everything was in euros
    // back then.
    private static Upcasters LedgerUpcasters() =>
        new Upcasters().Upcast(CreditedV1, @event =>
        {
            var data = @event.Data.DeepClone();
            data["currency"] = "EUR";

            return [@event with { Type = Credited.EventType, Data = data }];
        });

    private static async Task ApplyAsync(IProjection projection, params IEnumerable<Event> events)
    {
        foreach (var @event in events)
        {
            await projection.ApplyAsync(@event, TestContext.Current.CancellationToken);
        }
    }

    // Adds the amount only after a while, so that a projection that does not wait for the task has
    // gone on before.
    private static async Task AddLaterAsync(List<int> applied, int amount)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(20), TestContext.Current.CancellationToken);
        applied.Add(amount);
    }

    private static async Task FailLaterAsync(Exception failure)
    {
        await Task.Yield();

        throw failure;
    }

    private sealed class Ledger : IResumableProjection
    {
        private readonly TypedProjection _projection;

        public Ledger()
        {
            _projection = new TypedProjection().On<Credited>(envelope => Total += envelope.Data.Amount);
        }

        public int Total { get; private set; }

        public string? Checkpoint { get; private set; }

        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => _projection.ApplyAsync(@event, cancellationToken);

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult(Checkpoint);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken)
        {
            Checkpoint = eventId;

            return Task.CompletedTask;
        }
    }

    public sealed record Credited(int Amount, string Currency) : IEvent<Credited>
    {
        public static string EventType => "io.architecturekit.test.typed-projection.credited";
    }

    public sealed record Reset : IEvent<Reset>
    {
        public static string EventType => "io.architecturekit.test.typed-projection.reset";
    }
}
