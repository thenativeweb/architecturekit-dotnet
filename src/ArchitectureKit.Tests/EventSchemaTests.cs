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
        Assert.Contains("country", exception.Description, StringComparison.Ordinal);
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
