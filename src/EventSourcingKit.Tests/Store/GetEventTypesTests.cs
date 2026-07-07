using System;
using System.Linq;
using System.Threading.Tasks;
using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Xunit;

namespace EventSourcingKit.Tests.Store;

public class GetEventTypesTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public async Task GetEventTypes()
    {
        var eventStore = Get<IEventStore>();

        var bookRegistered = new BookRegisteredEventV1(
            Guid.CreateVersion7(),
            "The Great Book",
            "John Doe"
        );
        var bookRegisteredCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookRegistered.BookId}"),
            Data: bookRegistered
        );
        await eventStore.StoreEvents(
            [bookRegisteredCandidate],
            [new IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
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
