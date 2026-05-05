using FluentAssertions;
using Pulse.Store;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.Store;

public class EventSchemaRegistrationTests(
    ITestOutputHelper testOutputHelper,
    TestContainerFixture fixture
) : TestBed<TestContainerFixture>(testOutputHelper, fixture)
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

