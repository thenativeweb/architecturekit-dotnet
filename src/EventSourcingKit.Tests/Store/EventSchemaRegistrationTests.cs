using System.Threading.Tasks;
using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Xunit;

namespace EventSourcingKit.Tests.Store;

public class EventSchemaRegistrationTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public async Task RegistersEventSchemas()
    {
        var eventSchemaRegistrar = Get<IEventSchemaRegistrar>();
        await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(TestContext.Current.CancellationToken);

        var eventStore = Get<IEventStore>();

        var eventType = await eventStore.GetEventType(
            EventTypeHelper.GetTypeFor<BookCheckedOutEventV1>(),
            TestContext.Current.CancellationToken
        );

        eventType.Schema.Should().NotBeNull();
    }
}

