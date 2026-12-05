using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using EventSourcingDb.Types;
using Xunit;

namespace ArchitectureKit.Tests;

public class UpcastersTests
{
    private const string CreditedV1 = "io.architecturekit.test.credited.v1";

    private const string CreditedV2 = "io.architecturekit.test.credited.v2";

    private const string CreditedV3 = "io.architecturekit.test.credited.v3";

    private static readonly DateTimeOffset _time = new(2026, 12, 5, 10, 30, 0, TimeSpan.Zero);

    [Fact]
    public void CreatesAnEventForATestOfASingleUpcaster()
    {
        var data = new JsonObject { ["amount"] = 10 };

        var @event = new UpcastEvent(CreditedV1, data);

        Assert.Equal(CreditedV1, @event.Type);
        Assert.Same(data, @event.Data);
        Assert.Equal("/", @event.Subject);
        Assert.Equal("0", @event.Id);
        Assert.Equal(DateTimeOffset.UnixEpoch, @event.Time);
        Assert.Equal("", @event.Source);
    }

    [Fact]
    public void TakesAStoredEventAsItIs()
    {
        var @event = UpcastEvent.FromStored(Stored(CreditedV1, """{"amount":10}"""));

        Assert.Equal(CreditedV1, @event.Type);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["amount"] = 10 }, @event.Data));
        Assert.Equal("/ledger/1", @event.Subject);
        Assert.Equal("7", @event.Id);
        Assert.Equal(_time, @event.Time);
        Assert.Equal("https://test.architecturekit.io", @event.Source);
    }

    [Fact]
    public void KeepsWhatAnUpcasterOnlyReadsWhenItChangesTheTypeAndTheData()
    {
        var @event = UpcastEvent.FromStored(Stored(CreditedV1, """{"amount":10}"""));

        var upcasted = @event with { Type = CreditedV2, Data = new JsonObject { ["amount"] = 10, ["currency"] = "EUR" } };

        Assert.Equal(CreditedV2, upcasted.Type);
        Assert.Equal("/ledger/1", upcasted.Subject);
        Assert.Equal("7", upcasted.Id);
        Assert.Equal(_time, upcasted.Time);
        Assert.Equal("https://test.architecturekit.io", upcasted.Source);
    }

    // The data is a tree, which is compared by what it holds rather than as the instance it is, so
    // that an upcaster can be tested by the events it returns.
    [Fact]
    public void EqualsAnEventWithTheSameValues()
    {
        var @event = new UpcastEvent(CreditedV1, new JsonObject { ["amount"] = 10 });
        var same = new UpcastEvent(CreditedV1, new JsonObject { ["amount"] = 10 });

        Assert.Equal(@event, same);
        Assert.Equal(@event.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(@event, same with { Data = new JsonObject { ["amount"] = 11 } });
        Assert.NotEqual(@event, same with { Type = CreditedV2 });
    }

    [Fact]
    public void PassesAnEventWithoutAnUpcasterThrough()
    {
        var @event = UpcastEvent.FromStored(Stored(CreditedV3, """{"amount":1,"currency":"USD"}"""));

        Assert.Equal([@event], LedgerUpcasters().Apply(@event));
    }

    [Fact]
    public void ChainsUpcastersToReachTheCurrentShape()
    {
        var @event = UpcastEvent.FromStored(Stored(CreditedV1, """{"amount":10}"""));

        var upcasted = Assert.Single(LedgerUpcasters().Apply(@event));

        // The v1 event went through two steps and arrived with an upper case currency, which only
        // the second upcaster produces.
        Assert.Equal(CreditedV3, upcasted.Type);
        Assert.True(JsonNode.DeepEquals(new JsonObject { ["amount"] = 10, ["currency"] = "EUR" }, upcasted.Data));
        Assert.Equal("/ledger/1", upcasted.Subject);
        Assert.Equal("7", upcasted.Id);
    }

    [Fact]
    public void SplitsOneEventIntoSeveral()
    {
        var upcasters = new Upcasters().Upcast("io.architecturekit.test.credited.batch", @event =>
        [
            @event with { Type = CreditedV3, Data = new JsonObject { ["amount"] = 3, ["currency"] = "EUR" } },
            @event with { Type = CreditedV3, Data = new JsonObject { ["amount"] = 4, ["currency"] = "EUR" } },
        ]);

        var upcasted = upcasters.Apply(UpcastEvent.FromStored(Stored("io.architecturekit.test.credited.batch", "{}")));

        Assert.Equal([3, 4], upcasted.Select(@event => @event.Data["amount"]!.GetValue<int>()));
        Assert.All(upcasted, @event => Assert.Equal(CreditedV3, @event.Type));
    }

    [Fact]
    public void DropsAnEventForWhichAnUpcasterReturnsNone()
    {
        var upcasters = new Upcasters().Upcast("io.architecturekit.test.obsolete", _ => []);

        Assert.Empty(upcasters.Apply(new UpcastEvent("io.architecturekit.test.obsolete", new JsonObject())));
    }

    [Fact]
    public void ReportsTheFailureOfAnUpcasterAsPermanent()
    {
        var cause = new InvalidOperationException("The amount is missing.");
        var upcasters = new Upcasters().Upcast(CreditedV1, _ => throw cause);

        var exception = Assert.Throws<PermanentException>(() => upcasters.Apply(new UpcastEvent(CreditedV1, new JsonObject())));

        Assert.Equal($"Upcasting the event type '{CreditedV1}' failed.", exception.Message);
        Assert.Same(cause, exception.InnerException);
    }

    [Fact]
    public void RunsSixteenStepsAtMost()
    {
        var upcasters = new Upcasters();
        for (var step = 0; step < 17; step++)
        {
            var next = $"io.architecturekit.test.step.{step + 1}";
            upcasters.Upcast($"io.architecturekit.test.step.{step}", @event => [@event with { Type = next }]);
        }

        var sixteen = Assert.Single(upcasters.Apply(new UpcastEvent("io.architecturekit.test.step.1", new JsonObject())));
        Assert.Equal("io.architecturekit.test.step.17", sixteen.Type);

        var exception = Assert.Throws<PermanentException>(() => upcasters.Apply(new UpcastEvent("io.architecturekit.test.step.0", new JsonObject())));
        Assert.Equal(
            "Upcasting the event type 'io.architecturekit.test.step.16' exceeded 16 steps; check for an upcaster that keeps its event type.",
            exception.Message);
    }

    [Fact]
    public void StopsAnUpcasterThatKeepsItsEventType()
    {
        var upcasters = new Upcasters().Upcast("io.architecturekit.test.loop", @event => [@event]);

        var exception = Assert.Throws<PermanentException>(() => upcasters.Apply(new UpcastEvent("io.architecturekit.test.loop", new JsonObject())));

        Assert.Equal(
            "Upcasting the event type 'io.architecturekit.test.loop' exceeded 16 steps; check for an upcaster that keeps its event type.",
            exception.Message);
    }

    // The null-forgiving operator passes what an upcaster can return, although the compiler warns
    // against it.
    [Fact]
    public void RefusesWhatIsNullAmongTheEventsAnUpcasterReturns()
    {
        var returningNull = new Upcasters().Upcast(CreditedV1, _ => null!);
        var returningNullEvent = new Upcasters().Upcast(CreditedV1, _ => [null!]);

        var refusal = Assert.Throws<PermanentException>(() => returningNull.Apply(new UpcastEvent(CreditedV1, new JsonObject())));
        Assert.Equal($"The upcaster for the event type '{CreditedV1}' returned null.", refusal.Message);

        refusal = Assert.Throws<PermanentException>(() => returningNullEvent.Apply(new UpcastEvent(CreditedV1, new JsonObject())));
        Assert.Equal($"The upcaster for the event type '{CreditedV1}' returned an event that is null.", refusal.Message);
    }

    // Registering the same event type twice is a mistake in the code, which would otherwise
    // replace an upcaster without notice.
    [Fact]
    public void RefusesASecondUpcasterForTheSameEventType()
    {
        var upcasters = new Upcasters().Upcast(CreditedV1, @event => [@event]);

        var exception = Assert.Throws<ArgumentException>(() => upcasters.Upcast(CreditedV1, @event => [@event]));

        Assert.Equal("from", exception.ParamName);
        Assert.Equal(new ArgumentException($"The event type '{CreditedV1}' already has an upcaster.", "from").Message, exception.Message);
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    [Fact]
    public void RefusesNull()
    {
        Assert.Throws<ArgumentNullException>(() => new Upcasters().Upcast(null!, @event => [@event]));
        Assert.Throws<ArgumentNullException>(() => new Upcasters().Upcast(CreditedV1, null!));
        Assert.Throws<ArgumentNullException>(() => new UpcastEvent(null!, new JsonObject()));
        Assert.Throws<ArgumentNullException>(() => new UpcastEvent(CreditedV1, null!));
    }

    // Reaches the current shape from the older ones, one step per version: v1 had no currency, and
    // v2 spelled it in lower case.
    private static Upcasters LedgerUpcasters() =>
        new Upcasters()
            .Upcast(CreditedV1, @event =>
            [
                @event with { Type = CreditedV2, Data = new JsonObject { ["amount"] = @event.Data["amount"]?.DeepClone(), ["currency"] = "eur" } },
            ])
            .Upcast(CreditedV2, @event =>
            [
                @event with
                {
                    Type = CreditedV3,
                    Data = new JsonObject { ["amount"] = @event.Data["amount"]?.DeepClone(), ["currency"] = @event.Data["currency"]!.GetValue<string>().ToUpperInvariant() },
                },
            ]);

    private static Event Stored(string type, string data) =>
        EventSourcingDbModelFactory.Event(
            id: "7",
            time: _time,
            source: "https://test.architecturekit.io",
            subject: "/ledger/1",
            type: type,
            data: JsonSerializer.Deserialize<JsonElement>(data));
}
