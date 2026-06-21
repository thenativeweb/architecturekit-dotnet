using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Tests.Store;

public class EventSchemaRegistrationTests(
    ITestOutputHelper testOutputHelper,
    Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegistersEventSchemas()
    {
        var eventSchemaRegistrar = fixture.Get<IEventSchemaRegistrar>(testOutputHelper);
        await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(TestContext.Current.CancellationToken);

        var eventStore = fixture.Get<IEventStore>(testOutputHelper);

        var eventType = await eventStore.GetEventType(
            EventTypeHelper.GetTypeFor<BookCheckedOutEventV1>(),
            TestContext.Current.CancellationToken
        );

        eventType.Schema.Should().NotBeNull();
    }
}

