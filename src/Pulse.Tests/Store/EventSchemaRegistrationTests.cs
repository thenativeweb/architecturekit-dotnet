using System.Threading.Tasks;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Abstractions;

namespace Pulse.Tests.Store;

public class EventSchemaRegistrationTests : IClassFixture<Fixture>
{
    private readonly ITestOutputHelper _testOutputHelper;
    private readonly Fixture _fixture;

    public EventSchemaRegistrationTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
    )
    {
        _testOutputHelper = testOutputHelper;
        _fixture = fixture;
    }
    [Fact]
    public async Task RegistersEventSchemas()
    {
        var eventSchemaRegistrar = _fixture.Get<IEventSchemaRegistrar>(_testOutputHelper);
        await eventSchemaRegistrar.RegisterEventSchemasIfApplicable(TestContext.Current.CancellationToken);

        var eventStore = _fixture.Get<IEventStore>(_testOutputHelper);

        var eventType = await eventStore.GetEventType(
            EventTypeHelper.GetTypeFor<BookCheckedOutEventV1>(),
            TestContext.Current.CancellationToken
        );

        eventType.Schema.Should().NotBeNull();
    }
}
