using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class EventSchemaTests(DatabaseFixture database)
{
    private const string Source = "https://test.architecturekit.io";

    // The event type that the late fees share is unique to this run, since the test that registers
    // its schema shares the database with all other tests, and a registered schema can never change.
    private static readonly string _lateFeeEventType = UniqueNames.EventType("late-fee");

    [Fact]
    public void ReturnsTheOwnSchemaOfAnEventThatHasOne()
    {
        var eventSchema = EventSchema.Of<Incremented>();

        Assert.Equal("io.architecturekit.test.incremented", eventSchema.EventType);
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"by": {"type": "integer", "minimum": 1}}, "required": ["by"]}
            """, eventSchema.Schema);
    }

    [Fact]
    public void DerivesTheSchemaOfAnEventWithoutOne()
    {
        var eventSchema = EventSchema.Of<Noted>();

        Assert.Equal(Noted.EventType, eventSchema.EventType);
        SchemaAssert.Equal(Schemas.Derive<Noted>().ToJsonString(), eventSchema.Schema);
    }

    [Fact]
    public void UsesTheOwnSchemaOfAnEventThatImplementsItAgain()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"amount": {"type": "number"}, "reason": {"type": "string", "minLength": 1}},
             "required": ["amount", "reason"]}
            """, EventSchema.Of<FeeWaived>().Schema);
    }

    [Fact]
    public void UsesTheOwnSchemaOfAGenericEvent()
    {
        SchemaAssert.Equal("""
            {"type": "object", "additionalProperties": false,
             "properties": {"value": {}}, "required": ["value"]}
            """, EventSchema.Of<LabelChanged<int>>().Schema);
    }

    // An own schema may start from the derived one and extend it, here by what the derived one
    // cannot say: that at least one of the optional properties is written.
    [Fact]
    public void UsesAnOwnSchemaThatStartsFromTheDerivedOne()
    {
        const string expected = """
            {"type": "object", "additionalProperties": false,
             "properties": {"title": {"type": "string"}, "author": {"type": "string"}}, "minProperties": 1}
            """;

        SchemaAssert.Equal(expected, EventSchema.Of<BookCorrected>().Schema);
        SchemaAssert.Equal(expected, Assert.Single(new State<int>(0).Ignore<BookCorrected>().Schemas).Schema);
    }

    // A state derives the schema of every event it has a rule for as EventSchema.Of does, whether
    // it evolves by the event or ignores it.
    [Theory]
    [InlineData("an own schema, by Evolve")]
    [InlineData("an own schema, by Ignore")]
    [InlineData("a derived schema, by Evolve")]
    [InlineData("a derived schema, by Ignore")]
    [InlineData("an own schema that is implemented again")]
    [InlineData("the own schema of a generic event")]
    [InlineData("a derived schema with a property of type JsonElement, by Evolve")]
    [InlineData("a derived schema with a property of type JsonElement, by Ignore")]
    public void PutsWhatItReturnsIntoTheSchemasOfAState(string name)
    {
        var (expected, state) = name switch
        {
            "an own schema, by Evolve" => (EventSchema.Of<Incremented>(), new State<int>(0).Evolve<Incremented>((count, _) => count + 1)),
            "an own schema, by Ignore" => (EventSchema.Of<Incremented>(), new State<int>(0).Ignore<Incremented>()),
            "a derived schema, by Evolve" => (EventSchema.Of<Noted>(), new State<int>(0).Evolve<Noted>((count, _) => count + 1)),
            "a derived schema, by Ignore" => (EventSchema.Of<Noted>(), new State<int>(0).Ignore<Noted>()),
            "an own schema that is implemented again" => (EventSchema.Of<FeeWaived>(), new State<int>(0).Evolve<FeeWaived>((count, _) => count + 1)),
            "the own schema of a generic event" => (EventSchema.Of<LabelChanged<int>>(), new State<int>(0).Evolve<LabelChanged<int>>((count, _) => count + 1)),
            "a derived schema with a property of type JsonElement, by Evolve" => (EventSchema.Of<Remarked>(), new State<int>(0).Evolve<Remarked>((count, _) => count + 1)),
            "a derived schema with a property of type JsonElement, by Ignore" => (EventSchema.Of<Remarked>(), new State<int>(0).Ignore<Remarked>()),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, "There is no such case."),
        };

        var schema = Assert.Single(state.Schemas);
        Assert.Equal(expected.EventType, schema.EventType);
        Assert.True(JsonNode.DeepEquals(expected.Schema, schema.Schema));
    }

    // A record compares a JsonObject by reference, so two schemas are compared by their JSON
    // instead, as an UpcastEvent compares its data.
    [Fact]
    public void IsEqualToTheSameSchemaDerivedAgain()
    {
        Assert.Equal(EventSchema.Of<Incremented>(), EventSchema.Of<Incremented>());
        Assert.Equal(EventSchema.Of<Noted>(), EventSchema.Of<Noted>());
        Assert.True(EventSchema.Of<Noted>() == EventSchema.Of<Noted>());
        Assert.Equal(EventSchema.Of<Noted>().GetHashCode(), EventSchema.Of<Noted>().GetHashCode());
    }

    [Fact]
    public void IsEqualToASchemaWrittenByHandThatHoldsTheSameJson()
    {
        var written = new EventSchema("io.architecturekit.test.incremented", new JsonObject
        {
            ["required"] = new JsonArray("by"),
            ["properties"] = new JsonObject { ["by"] = new JsonObject { ["minimum"] = 1, ["type"] = "integer" } },
            ["additionalProperties"] = false,
            ["type"] = "object",
        });

        Assert.Equal(written, EventSchema.Of<Incremented>());
        Assert.Equal(written.GetHashCode(), EventSchema.Of<Incremented>().GetHashCode());
    }

    [Fact]
    public void IsNotEqualToASchemaOfAnotherEventTypeOrWithOtherJson()
    {
        var schema = EventSchema.Of<Incremented>();

        Assert.NotEqual(schema, schema with { EventType = "io.architecturekit.test.decremented" });
        Assert.NotEqual(schema, schema with { Schema = new JsonObject { ["type"] = "object" } });
        Assert.True(schema != schema with { Schema = new JsonObject { ["type"] = "object" } });
        Assert.False(schema.Equals(null));
    }

    [Fact]
    public void HandsOutSchemasOfAStateThatAreEqualEveryTime()
    {
        var state = new State<int>(0).Ignore<Incremented>().Ignore<Noted>();

        Assert.Equal(state.Schemas, state.Schemas);
        Assert.Equal([EventSchema.Of<Incremented>(), EventSchema.Of<Noted>()], state.Schemas);
    }

    // The schema is a tree that can be changed, which would change the hash code of a schema that
    // is a key of a dictionary, so the hash code leaves it out.
    [Fact]
    public void KeepsItsHashCodeWhenItsSchemaIsChanged()
    {
        var schema = EventSchema.Of<Incremented>();
        var hashCode = schema.GetHashCode();

        schema.Schema["changed"] = true;

        Assert.Equal(hashCode, schema.GetHashCode());
    }

    [Fact]
    public void ReturnsASchemaThatBelongsToTheCaller()
    {
        EventSchema.Of<Incremented>().Schema.Add("changed", true);
        EventSchema.Of<Noted>().Schema.Add("changed", true);

        Assert.False(EventSchema.Of<Incremented>().Schema.ContainsKey("changed"));
        Assert.False(EventSchema.Of<Noted>().Schema.ContainsKey("changed"));
    }

    [Fact]
    public void RefusesAnEventThatInheritsItsOwnSchemaAndNamesTheEventType()
    {
        var exception = Assert.Throws<InvalidOperationException>(EventSchema.Of<FeeCharged>);

        Assert.Equal(
            "The schema of the event type 'io.architecturekit.test.fee-charged' cannot be derived from " +
            "'ArchitectureKit.Tests.EventSchemaTests.FeeCharged', since 'ArchitectureKit.Tests.EventSchemaTests.FeeCharged' " +
            "inherits its own schema from 'ArchitectureKit.Tests.Money', and that schema describes " +
            "'ArchitectureKit.Tests.Money' alone. Give 'ArchitectureKit.Tests.EventSchemaTests.FeeCharged' its own " +
            "schema, or use composition instead of inheritance.",
            exception.Message);
    }

    [Fact]
    public void RefusesAnEventWhoseSchemaCannotBeDerivedAndNamesTheEventType()
    {
        var exception = Assert.Throws<InvalidOperationException>(EventSchema.Of<Unregistrable>);

        Assert.StartsWith(
            "The schema of the event type 'io.architecturekit.test.unregistrable' cannot be derived from " +
            "'ArchitectureKit.Tests.EventSchemaTests.Unregistrable', since its property 'secret' uses the type " +
            "'ArchitectureKit.Tests.Secret', which is written by a converter of its own.",
            exception.Message);
    }

    [Fact]
    public void RefusesAnEventThatInheritsItsOwnSchemaInAStateAsItDoes()
    {
        var message = Assert.Throws<InvalidOperationException>(EventSchema.Of<FeeCharged>).Message;

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => new State<int>(0).Evolve<FeeCharged>((count, _) => count + 1)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => new State<int>(0).Ignore<FeeCharged>()).Message);
    }

    [Fact]
    public void RefusesAnEventWhoseSchemaCannotBeDerivedInAStateAsItDoes()
    {
        var message = Assert.Throws<InvalidOperationException>(EventSchema.Of<Unregistrable>).Message;

        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => new State<int>(0).Evolve<Unregistrable>((count, _) => count + 1)).Message);
        Assert.Equal(message, Assert.Throws<InvalidOperationException>(() => new State<int>(0).Ignore<Unregistrable>()).Message);
    }

    [Fact]
    public void RefusesAnAbstractEventType()
    {
        var exception = Assert.Throws<InvalidOperationException>(EventSchema.Of<AbstractEvent>);

        Assert.Contains("since 'ArchitectureKit.Tests.EventSchemaTests.AbstractEvent' is abstract.", exception.Message);
    }

    [Fact]
    public void RefusesAnEventWhoseOwnSchemaIsNull()
    {
        var exception = Assert.Throws<InvalidOperationException>(EventSchema.Of<NullSchemaEvent>);

        Assert.Contains("since 'ArchitectureKit.Tests.NullSchemaEvent' returns null as its own schema.", exception.Message);
    }

    [Fact]
    public async Task IsAcceptedAndCheckedByTheDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var subject = UniqueNames.Subject("noted");
        var eventSchema = EventSchema.Of<Noted>();

        await database.Client.RegisterEventSchemaAsync(
            eventSchema.EventType,
            JsonSerializer.SerializeToElement<JsonNode>(eventSchema.Schema),
            cancellationToken);

        await database.Client.WriteEventsAsync(
            [Candidate(subject, new Noted("first", [], Country: null, DateTimeOffset.UtcNow))],
            token: cancellationToken);

        var exception = await Assert.ThrowsAsync<DbApiException>(() => database.Client.WriteEventsAsync(
            [Candidate(subject, new Noted("second", [], new Country("Germany"), DateTimeOffset.UtcNow))],
            token: cancellationToken));

        // A database that offers just the v1 API, such as EventSourcingDB 1.2.0, refuses the event
        // as well, but does not name the property that does not match.
        if (!await database.OffersJustTheV1ApiAsync())
        {
            Assert.Contains("country", exception.Description, StringComparison.Ordinal);
        }
    }

    // Building the state fails, so its schemas never reach the database. Had the inherited schema
    // been registered for the event type, the own schema registered for it afterwards would differ
    // from it and be refused.
    [Fact]
    public async Task RefusesBeforeAnythingIsRegisteredAndLeavesTheEventTypeFree()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new Store(database.Client, Source);
        var subject = UniqueNames.Subject("late-fee");

        Assert.Throws<InvalidOperationException>(() => new State<int>(0).Evolve<LateFeeCharged>((count, _) => count + 1));

        var state = new State<int>(0).Evolve<LateFeeChargedWithSchema>((count, _) => count + 1);
        await store.RegisterSchemasAsync(state.Schemas, cancellationToken);

        await database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, _lateFeeEventType, JsonSerializer.SerializeToElement(new { amount = 5, reason = "late" }))],
            token: cancellationToken);
        Assert.Equal(1, await store.LoadAsync(state, subject, cancellationToken));

        var exception = await Assert.ThrowsAsync<DbApiException>(() => database.Client.WriteEventsAsync(
            [new EventCandidate(Source, subject, _lateFeeEventType, JsonSerializer.SerializeToElement(new { amount = 5, reason = "" }))],
            token: cancellationToken));
        Assert.Equal(ErrorCodes.EventSchemaViolated, exception.Code);
    }

    private static EventCandidate Candidate(string subject, Noted noted) =>
        new(Source, subject, Noted.EventType, JsonSerializer.SerializeToElement(noted, JsonFormat.Options));

    private sealed record Incremented(int By) : IEvent<Incremented>, IDescribesSchema
    {
        public static string EventType => "io.architecturekit.test.incremented";

        public static JsonObject Schema => new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject { ["by"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 } },
            ["required"] = new JsonArray("by"),
        };
    }

    // The event type is unique to this run, since the test that registers its schema shares the
    // database with all other tests, and a registered schema can never change.
    private sealed record Noted(
        string Text,
        List<string> Tags,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Country? Country,
        DateTimeOffset At) : IEvent<Noted>
    {
        public static string EventType { get; } = UniqueNames.EventType("noted");
    }

    private sealed class FeeCharged : Money, IEvent<FeeCharged>
    {
        public static string EventType => "io.architecturekit.test.fee-charged";

        public string Reason { get; init; } = "";
    }

    private sealed class FeeWaived : Money, IEvent<FeeWaived>, IDescribesSchema
    {
        public static string EventType => "io.architecturekit.test.fee-waived";

        public string Reason { get; init; } = "";

        static JsonObject IDescribesSchema.Schema => new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject
            {
                ["amount"] = new JsonObject { ["type"] = "number" },
                ["reason"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
            },
            ["required"] = new JsonArray("amount", "reason"),
        };
    }

    private sealed class LabelChanged<TValue> : Labeled<TValue>, IEvent<LabelChanged<TValue>>, IDescribesSchema
    {
        public static string EventType => "io.architecturekit.test.label-changed";

        static JsonObject IDescribesSchema.Schema => Labeled<TValue>.Schema;
    }

    private sealed class LateFeeCharged : Money, IEvent<LateFeeCharged>
    {
        public static string EventType => _lateFeeEventType;

        public string Reason { get; init; } = "";
    }

    private sealed class LateFeeChargedWithSchema : Money, IEvent<LateFeeChargedWithSchema>, IDescribesSchema
    {
        public static string EventType => _lateFeeEventType;

        public string Reason { get; init; } = "";

        static JsonObject IDescribesSchema.Schema => new()
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = new JsonObject
            {
                ["amount"] = new JsonObject { ["type"] = "number", ["minimum"] = 0 },
                ["reason"] = new JsonObject { ["type"] = "string", ["minLength"] = 1 },
            },
            ["required"] = new JsonArray("amount", "reason"),
        };
    }

    private sealed record BookCorrected(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Author) : IEvent<BookCorrected>, IDescribesSchema
    {
        public static string EventType => "io.architecturekit.test.book-corrected";

        public static JsonObject Schema
        {
            get
            {
                var derived = Schemas.Derive<BookCorrected>();
                derived["minProperties"] = 1;

                return derived;
            }
        }
    }

    private sealed record Remarked(JsonElement Note) : IEvent<Remarked>
    {
        public static string EventType => "io.architecturekit.test.remarked";
    }

    private sealed class Unregistrable : IEvent<Unregistrable>
    {
        public static string EventType => "io.architecturekit.test.unregistrable";

        public Secret Secret { get; init; } = new();
    }

    private abstract class AbstractEvent : IEvent<AbstractEvent>
    {
        public static string EventType => "io.architecturekit.test.abstract";
    }
}

// An own schema can be null only if the nullable annotations are ignored, which is what code
// without a nullable context does, so this event is declared without one on purpose.
#nullable disable
internal sealed class NullSchemaEvent : IEvent<NullSchemaEvent>, IDescribesSchema
{
    public static string EventType => "io.architecturekit.test.null-schema";

    public static JsonObject Schema => null;
}
#nullable restore
