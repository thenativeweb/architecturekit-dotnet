using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

// A registered schema cannot change, and schemas are global per event type, so every test registers
// event types of its own.
public class RegisterSchemasTests(DatabaseFixture database)
{
    private const string Source = "https://architecturekit.test";

    private const string TextSchema = """{"type":"object","properties":{"text":{"type":"string"}},"required":["text"],"additionalProperties":false}""";

    // The same schema as TextSchema, with its properties in another order.
    private const string ReorderedTextSchema = """{"additionalProperties":false,"required":["text"],"type":"object","properties":{"text":{"type":"string"}}}""";

    private const string TextAndTagsSchema = """{"type":"object","properties":{"text":{"type":"string"},"tags":{"type":"array"}},"required":["text"],"additionalProperties":false}""";

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        var store = new Store(database.Client, Source);

        Assert.Throws<ArgumentNullException>(() => { _ = store.RegisterSchemasAsync(null!, TestContext.Current.CancellationToken); });
    }

    [Fact]
    public async Task RegistersTheSchemasAndChecksThemOnEveryStart()
    {
        var first = UniqueNames.EventType("register-schemas.first");
        var second = UniqueNames.EventType("register-schemas.second");
        var store = new Store(database.Client, Source);
        EventSchema[] schemas = [new(first, Schema(TextSchema)), new(second, Schema(TextAndTagsSchema))];

        await store.RegisterSchemasAsync([.. schemas, .. schemas], TestContext.Current.CancellationToken);
        await store.RegisterSchemasAsync(schemas, TestContext.Current.CancellationToken);

        var registered = await ReadRegisteredSchemasAsync();
        Assert.True(JsonElement.DeepEquals(Element(TextSchema), registered[first]));
        Assert.True(JsonElement.DeepEquals(Element(TextAndTagsSchema), registered[second]));
    }

    // Like the database, the kit compares schemas as JSON, in which the order of the properties of
    // an object does not matter.
    [Fact]
    public async Task TakesASchemaWithItsPropertiesInAnotherOrderForTheSame()
    {
        var eventType = UniqueNames.EventType("register-schemas.reordered");
        var store = new Store(database.Client, Source);

        await store.RegisterSchemasAsync([new(eventType, Schema(TextSchema)), new(eventType, Schema(ReorderedTextSchema))], TestContext.Current.CancellationToken);
        await store.RegisterSchemasAsync([new(eventType, Schema(ReorderedTextSchema))], TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task KeepsTheDatabaseWritable()
    {
        var subject = UniqueNames.Subject("register-schemas");
        var eventTypes = new[] { "a", "b", "c", "d", "e" }.Select(name => UniqueNames.EventType($"register-schemas.writable.{name}")).ToArray();

        // The checked event type must not be the last one: after reading a single event type that
        // further event types follow, EventSourcingDB 1.2.0 stops answering writes.
        foreach (var eventType in eventTypes[..4])
        {
            await WriteAsync(subject, eventType, "{}");
        }

        // The schema names its properties, even though there are none, since EventSourcingDB 1.2.0,
        // the version this test is about, refuses a schema without them.
        for (var round = 0; round < 2; round++)
        {
            await new Store(database.Client, Source).RegisterSchemasAsync([new(eventTypes[1], Schema("""{"type":"object","properties":{}}"""))], TestContext.Current.CancellationToken);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await database.Client.WriteEventsAsync([new EventCandidate(Source, subject, eventTypes[4], JsonDocument.Parse("{}").RootElement)], token: timeout.Token);
    }

    [Fact]
    public async Task FailsPermanentlyOnAnInvalidSchemaAndNamesTheEventType()
    {
        var eventType = UniqueNames.EventType("register-schemas.invalid");

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            new Store(database.Client, Source).RegisterSchemasAsync([new(eventType, Schema("""{"type":"this-is-not-a-json-schema-type"}"""))], TestContext.Current.CancellationToken));

        Assert.Equal($"Registering the schema of the event type '{eventType}' failed.", exception.Message);
        Assert.IsType<DbApiException>(exception.InnerException);
    }

    [Fact]
    public async Task FailsPermanentlyOnAChangedSchema()
    {
        var eventType = UniqueNames.EventType("register-schemas.changed");
        var store = new Store(database.Client, Source);
        await store.RegisterSchemasAsync([new(eventType, Schema(TextSchema))], TestContext.Current.CancellationToken);

        var exception = await Assert.ThrowsAsync<PermanentException>(() => store.RegisterSchemasAsync([new(eventType, Schema(TextAndTagsSchema))], TestContext.Current.CancellationToken));

        Assert.Equal(
            $"The schema of the event type '{eventType}' differs from the registered one, which cannot change; introduce a new event type and an upcaster instead.",
            exception.Message);
    }

    [Fact]
    public async Task FailsPermanentlyIfStoredEventsDoNotMatchTheSchema()
    {
        var eventType = UniqueNames.EventType("register-schemas.unmatched");
        await WriteAsync(UniqueNames.Subject("register-schemas"), eventType, """{"other":42}""");

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            new Store(database.Client, Source).RegisterSchemasAsync([new(eventType, Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.Equal($"The database refused the schema of the event type '{eventType}'.", exception.Message);

        // The database words the reason itself, and the wording differs between its versions, but
        // each of them names the property that is not allowed.
        var refusal = Assert.IsType<DbApiException>(exception.InnerException);
        Assert.Equal(ErrorCodes.EventSchemaViolated, refusal.Code);
        Assert.Contains("'other'", refusal.Description, StringComparison.Ordinal);
    }

    public static TheoryData<string, IEnumerable<EventSchema>, string> SchemasThatCannotBeRegistered => new()
    {
        {
            "a schema that is null",
            [new EventSchema("io.architecturekit.test.register-schemas.schemaless", null!)],
            "The event type 'io.architecturekit.test.register-schemas.schemaless' has no schema."
        },
        {
            "two schemas for one event type",
            [
                new EventSchema("io.architecturekit.test.register-schemas.twofold", Schema("""{"type":"object"}""")),
                new EventSchema("io.architecturekit.test.register-schemas.twofold", Schema(TextSchema)),
            ],
            "The event type 'io.architecturekit.test.register-schemas.twofold' has two different schemas."
        },
        {
            "a schema without an event type",
            [new EventSchema(null!, Schema(TextSchema))],
            "The schema at index 0 has no event type."
        },
        {
            "a null after another schema",
            [new EventSchema("io.architecturekit.test.register-schemas.first", Schema(TextSchema)), null!],
            "The schema at index 1 is null."
        },
    };

    [Theory]
    [MemberData(nameof(SchemasThatCannotBeRegistered))]
    public async Task RefusesWhatItCannotRegisterBeforeAskingTheDatabase(string name, IEnumerable<EventSchema> schemas, string message)
    {
        _ = name;
        var fakeDatabase = new FakeDatabase(_ => throw new InvalidOperationException("Nothing must be asked."));

        var exception = await Assert.ThrowsAsync<PermanentException>(() => new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync(schemas, TestContext.Current.CancellationToken));

        Assert.Equal(message, exception.Message);
        Assert.Empty(fakeDatabase.Requests);
    }

    [Fact]
    public async Task ReportsAnUnreachableDatabaseAsTransient()
    {
        var exception = await Assert.ThrowsAsync<TransientException>(() =>
            new Store(new UnreachableDatabase().CreateClient(), Source).RegisterSchemasAsync([new("io.architecturekit.test.register-schemas.first", Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.Equal("Reading the registered schemas failed.", exception.Message);
    }

    // Reading has no preconditions, so a 409 is a refusal of the request like any other.
    [Fact]
    public async Task ReportsAReadAnsweredWith409AsPermanent()
    {
        var fakeDatabase = new FakeDatabase("v1", _ => FakeDatabase.Status(HttpStatusCode.Conflict, "conflict"));

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new("io.architecturekit.test.register-schemas.first", Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.Equal("Reading the registered schemas failed.", exception.Message);
    }

    [Fact]
    public async Task ReportsAFailingReadAfterAConflictAsTransient()
    {
        var reads = 0;
        var fakeDatabase = new FakeDatabase(request => request.Path switch
        {
            FakeDatabase.ReadEventTypesPath when Interlocked.Increment(ref reads) > 1 => FakeDatabase.Status(HttpStatusCode.InternalServerError, "internal server error"),
            FakeDatabase.ReadEventTypesPath => FakeDatabase.EventTypes(),
            _ => FakeDatabase.Error(ErrorCodes.EventSchemaAlreadyRegistered, "an event schema is already registered"),
        });

        var exception = await Assert.ThrowsAsync<TransientException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new("io.architecturekit.test.register-schemas.first", Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.Equal("Reading the registered schemas failed.", exception.Message);
    }

    // Another instance registered the same schema between the read and the registration.
    [Theory]
    [InlineData(ErrorCodes.EventSchemaAlreadyRegistered)]
    [InlineData(ErrorCodes.EventSchemaViolated)]
    public async Task TakesASchemaThatWasRegisteredMeanwhileForRegistered(string code)
    {
        const string eventType = "io.architecturekit.test.register-schemas.meanwhile";
        var reads = 0;
        var fakeDatabase = new FakeDatabase(request => request.Path switch
        {
            FakeDatabase.ReadEventTypesPath when Interlocked.Increment(ref reads) > 1 => FakeDatabase.EventTypes((eventType, ReorderedTextSchema)),
            FakeDatabase.ReadEventTypesPath => FakeDatabase.EventTypes(),
            _ => FakeDatabase.Error(code, "refused"),
        });

        await new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new(eventType, Schema(TextSchema))], TestContext.Current.CancellationToken);

        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task ChecksASchemaThatWasRegisteredMeanwhile()
    {
        const string eventType = "io.architecturekit.test.register-schemas.meanwhile";
        var reads = 0;
        var fakeDatabase = new FakeDatabase(request => request.Path switch
        {
            FakeDatabase.ReadEventTypesPath when Interlocked.Increment(ref reads) > 1 => FakeDatabase.EventTypes((eventType, TextAndTagsSchema)),
            FakeDatabase.ReadEventTypesPath => FakeDatabase.EventTypes(),
            _ => FakeDatabase.Error(ErrorCodes.EventSchemaAlreadyRegistered, "an event schema is already registered"),
        });

        var exception = await Assert.ThrowsAsync<PermanentException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new(eventType, Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.StartsWith($"The schema of the event type '{eventType}' differs from the registered one", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SortsAnotherRefusalOfTheRegistrationLikeAnyFailureOfTheDatabase()
    {
        const string eventType = "io.architecturekit.test.register-schemas.shutting-down";
        var fakeDatabase = new FakeDatabase(request => request.Path == FakeDatabase.ReadEventTypesPath
            ? FakeDatabase.EventTypes()
            : FakeDatabase.Error(ErrorCodes.ServerShuttingDown, "the server is shutting down"));

        var exception = await Assert.ThrowsAsync<TransientException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new(eventType, Schema(TextSchema))], TestContext.Current.CancellationToken));

        Assert.Equal($"Registering the schema of the event type '{eventType}' failed.", exception.Message);
        Assert.Single(fakeDatabase.Requests, request => request.Path == FakeDatabase.ReadEventTypesPath);
    }

    [Fact]
    public async Task FailsWithTheTokenWhileReading()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Store(database.Client, Source).RegisterSchemasAsync([new(UniqueNames.EventType("register-schemas.canceled"), Schema(TextSchema))], cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal("Reading the registered schemas was canceled.", exception.Message);
    }

    // The token is canceled once the client is done with the answer to the read of the registered
    // schemas, so reading succeeds, and the first one to ask afterwards is the check right before a
    // schema would be registered.
    [Fact]
    public async Task RegistersNothingOnceTheTokenIsCanceled()
    {
        const string eventType = "io.architecturekit.test.register-schemas.never-registered";
        using var cancellation = new CancellationTokenSource();
        var fakeDatabase = new FakeDatabase(request =>
        {
            if (request.Path == FakeDatabase.ReadEventTypesPath)
            {
                var answer = FakeDatabase.EventTypes();
                answer.Content = new CancelingOnDisposeContent(answer.Content, cancellation);

                return answer;
            }

            return FakeDatabase.Accepted();
        });

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new(eventType, Schema(TextSchema))], cancellation.Token));

        Assert.Equal(cancellation.Token, exception.CancellationToken);
        Assert.Equal($"Registering the schema of the event type '{eventType}' was canceled.", exception.Message);
        Assert.DoesNotContain(fakeDatabase.Requests, request => request.Path == FakeDatabase.RegisterEventSchemaPath);
    }

    [Fact]
    public async Task FinishesARegistrationThatHasBegunAlthoughTheTokenIsCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        var fakeDatabase = new FakeDatabase(request =>
        {
            if (request.Path == FakeDatabase.ReadEventTypesPath)
            {
                return FakeDatabase.EventTypes();
            }

            cancellation.Cancel();
            return FakeDatabase.Accepted();
        });

        await new Store(fakeDatabase.CreateClient(), Source).RegisterSchemasAsync([new("io.architecturekit.test.register-schemas.finished", Schema(TextSchema))], cancellation.Token);

        Assert.Single(fakeDatabase.Requests, request => request.Path == FakeDatabase.RegisterEventSchemaPath);
    }

    // Content that cancels a token once the client disposes of it, which it does right after it
    // has read the last line, and before it hands back what it has read.
    private sealed class CancelingOnDisposeContent : HttpContent
    {
        private readonly HttpContent _inner;

        private readonly CancellationTokenSource _cancellation;

        public CancelingOnDisposeContent(HttpContent inner, CancellationTokenSource cancellation)
        {
            _inner = inner;
            _cancellation = cancellation;

            foreach (var header in inner.Headers)
            {
                Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => _inner.CopyToAsync(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cancellation.Cancel();
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private static JsonObject Schema(string json) => Assert.IsType<JsonObject>(JsonNode.Parse(json));

    private static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement;

    private async Task<Dictionary<string, JsonElement>> ReadRegisteredSchemasAsync()
    {
        var registered = new Dictionary<string, JsonElement>();
        await foreach (var eventType in database.Client.ReadEventTypesAsync(TestContext.Current.CancellationToken))
        {
            if (eventType.Schema is { } schema)
            {
                registered[eventType.Type] = schema;
            }
        }

        return registered;
    }

    private async Task WriteAsync(string subject, string eventType, string data)
    {
        await database.Client.WriteEventsAsync([new EventCandidate(Source, subject, eventType, JsonDocument.Parse(data).RootElement)], token: CancellationToken.None);
    }
}
