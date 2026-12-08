using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ArchitectureKit.Testing;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class TestDatabaseTests
{
    private const string Source = "https://architecturekit.test";

    private static readonly State<int> _countState = new State<int>(0).Evolve<BookBorrowed>((count, _) => count + 1);

    private static readonly Decider<BorrowBook, int> _borrowBook =
        Decider.For(_countState, (BorrowBook _, int _) => (IReadOnlyList<IEvent>)[new BookBorrowed()]);

    [Fact]
    public async Task IsTheSameForEveryTest()
    {
        var first = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var second = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);

        Assert.Same(first, second);
    }

    [Fact]
    public async Task HandsOutAStoreThatWritesAndReads()
    {
        var store = await TestDatabase.GetSharedStoreAsync(Source, _countState.Schemas, cancellationToken: TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("test-database");

        var written = await store.ExecuteAsync(_borrowBook, new BorrowBook(subject), TestContext.Current.CancellationToken);

        Assert.Equal(Source, Assert.Single(written).Source);
        Assert.Equal(1, await store.LoadAsync(_countState, subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task RegistersTheSchemas()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var eventType = UniqueNames.EventType("test-database.registered");

        await database.GetStoreAsync(Source, [new EventSchema(eventType, TextSchema())], cancellationToken: TestContext.Current.CancellationToken);

        var registered = await database.GetClient().ReadEventTypeAsync(eventType, TestContext.Current.CancellationToken);
        Assert.NotNull(registered.Schema);
    }

    [Fact]
    public async Task FailsForASchemaTheDatabaseRefuses()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var eventType = UniqueNames.EventType("test-database.refused");
        await database.GetClient().WriteEventsAsync(
            [new EventCandidate(Source, UniqueNames.Subject("test-database"), eventType, JsonNode.Parse("""{"other":42}""")!)],
            token: TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            database.GetStoreAsync(Source, [new EventSchema(eventType, TextSchema())], cancellationToken: TestContext.Current.CancellationToken));

        Assert.Equal($"The database refused the schema of the event type '{eventType}'.", exception.Message);
    }

    [Fact]
    public async Task CanBeReachedWithItsAddressAndApiToken()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var client = new Client(database.BaseUrl, database.ApiToken);

        await client.PingAsync(TestContext.Current.CancellationToken);
        await client.VerifyApiTokenAsync(TestContext.Current.CancellationToken);
    }

    // The database signs nothing, so a store that checks signatures refuses its events, which shows
    // that the store has the options it was given.
    [Fact]
    public async Task HandsItsOptionsToTheStore()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("test-database");
        var store = await database.GetStoreAsync(Source, _countState.Schemas, cancellationToken: TestContext.Current.CancellationToken);
        await store.ExecuteAsync(_borrowBook, new BorrowBook(subject), TestContext.Current.CancellationToken);

        var verifying = await TestDatabase.GetSharedStoreAsync(
            Source,
            _countState.Schemas,
            new StoreOptions { SignatureVerificationKey = TestKeys.AnotherVerificationKey },
            TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<UnverifiedException>(() => verifying.LoadAsync(_countState, subject, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandsOutAClientThatReadsAndWritesPastTheStore()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var store = await database.GetStoreAsync(Source, _countState.Schemas, cancellationToken: TestContext.Current.CancellationToken);
        var subject = UniqueNames.Subject("test-database");

        await database.GetClient().WriteEventsAsync(
            [new EventCandidate(Source, subject, BookBorrowed.EventType, JsonNode.Parse("{}")!)],
            token: TestContext.Current.CancellationToken);

        Assert.Equal(1, await store.LoadAsync(_countState, subject, TestContext.Current.CancellationToken));
    }

    // The tests share the database until the process ends, so a test that disposes of it, for
    // example with await using, must not take it away from the others.
    [Fact]
    public async Task KeepsTheSharedDatabaseWhenItIsDisposedOf()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);

        await database.DisposeAsync();

        await database.GetClient().PingAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task StartsADatabaseOfItsOwnWhichStopsOnceItIsDisposedOf()
    {
        var shared = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);
        var isolated = await TestDatabase.StartIsolatedAsync(TestContext.Current.CancellationToken);
        var client = isolated.GetClient();

        Assert.NotEqual(shared.BaseUrl, isolated.BaseUrl);
        await client.PingAsync(TestContext.Current.CancellationToken);

        await isolated.DisposeAsync();
        await isolated.DisposeAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => client.PingAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task HandsOutStoresOnADatabaseOfItsOwn()
    {
        await using var database = await TestDatabase.StartIsolatedAsync(TestContext.Current.CancellationToken);
        var store = await database.GetStoreAsync(Source, _countState.Schemas, new StoreOptions { ConflictRetries = 1 }, TestContext.Current.CancellationToken);

        await store.ExecuteAsync(_borrowBook, new BorrowBook("/books/42"), TestContext.Current.CancellationToken);

        var events = new List<Event>();
        await foreach (var @event in database.GetClient().ReadEventsAsync("/", new ReadEventsOptions(Recursive: true), TestContext.Current.CancellationToken))
        {
            events.Add(@event);
        }

        Assert.Equal("/books/42", Assert.Single(events).Subject);
    }

    [Fact]
    public async Task ReportsADatabaseThatCouldNotBeStarted()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDatabase.StartAsync(_ => throw new HttpRequestException("Docker is not running."), isShared: false, TestContext.Current.CancellationToken));
        var sharedException = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDatabase.StartAsync(_ => throw new HttpRequestException("Docker is not running."), isShared: true, TestContext.Current.CancellationToken));

        Assert.Equal("Starting a database failed: Docker is not running.", exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal("Starting the shared database failed: Docker is not running.", sharedException.Message);
    }

    [Fact]
    public async Task ReportsADatabaseThatCouldNotBeStopped()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestDatabase.StopAsync(_ => throw new HttpRequestException("The container is stuck.")));

        Assert.Equal("Stopping the database failed: The container is stuck.", exception.Message);
        Assert.IsType<HttpRequestException>(exception.InnerException);
    }

    [Fact]
    public async Task EndsWhenTheTokenIsCanceledWhileStarting()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => TestDatabase.StartIsolatedAsync(source.Token));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("preview", "preview")]
    public void RunsTheImageThatTheEnvironmentNamesAsForTheTestsOfTheClient(string? variable, string? imageTag)
    {
        Assert.Equal(imageTag, TestDatabase.ImageTagOf(variable));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public async Task RefusesNull()
    {
        var database = await TestDatabase.GetSharedAsync(TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentNullException>(() => TestDatabase.GetSharedStoreAsync(null!, [], cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => TestDatabase.GetSharedStoreAsync(Source, null!, cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => database.GetStoreAsync(null!, [], cancellationToken: TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => database.GetStoreAsync(Source, null!, cancellationToken: TestContext.Current.CancellationToken));
    }

    private static JsonObject TextSchema() =>
        new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["text"] = new JsonObject { ["type"] = "string" } },
            ["required"] = new JsonArray("text"),
            ["additionalProperties"] = false,
        };

    public sealed record BorrowBook(string Subject) : ICommand
    {
        public IReadOnlyList<Precondition> Preconditions => [Precondition.OnStateRead()];
    }

    public sealed record BookBorrowed : IEvent<BookBorrowed>
    {
        public static string EventType => "io.architecturekit.test.test-database.book-borrowed";
    }
}
