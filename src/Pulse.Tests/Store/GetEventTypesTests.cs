using System;
using System.Linq;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Abstractions;

namespace Pulse.Tests.Store;

public class GetEventTypesTests : IClassFixture<Fixture>
{
    private readonly ITestOutputHelper _testOutputHelper;
    private readonly Fixture _fixture;

    public GetEventTypesTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
    )
    {
        _testOutputHelper = testOutputHelper;
        _fixture = fixture;
    }

    [Fact]
    public async Task GetEventTypes()
    {
        var eventStore = _fixture.Get<IEventStore>(_testOutputHelper);

        var bookRegistered = new BookRegisteredEventV1(
            Guid.NewGuid(),
            "The Great Book",
            "John Doe"
        );
        var bookRegisteredCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookRegistered.BookId}"),
            Data: bookRegistered
        );
        await eventStore.StoreEvents(
            [bookRegisteredCandidate],
            [Precondition.IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
            TestContext.Current.CancellationToken
        );

        var eventTypes = await eventStore
            .GetEventTypes(TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var expectedType = new EventType(
            Type: EventTypeHelper.GetTypeFor<BookRegisteredEventV1>(),
            EventDataType: typeof(BookRegisteredEventV1),
            IsPhantom: false,
            Schema: null
        );
        eventTypes.Should().ContainSingle(t => t == expectedType);

        var eventType = await eventStore
            .GetEventType(
                EventTypeHelper.GetTypeFor<BookRegisteredEventV1>(),
                TestContext.Current.CancellationToken
            );

        eventType.Should().Be(expectedType);
    }
}
