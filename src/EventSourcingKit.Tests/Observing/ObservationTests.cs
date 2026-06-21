using EventSourcingKit.Observing;
using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Xunit;

namespace EventSourcingKit.Tests.Observing;

public class ObservationTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public async Task ObserveEvents()
    {
        var eventStore = Get<IEventStore>();

        await StartObserver();

        var userId = Guid.CreateVersion7();
        var userSignedUpEvent = new UserSignedUpEventV1(
            userId,
            "Maya User",
            "maya@example.com"
        );
        var userSignedUpEventCandidate = new EventCandidate(
            Subject: new Subject($"/users/{userSignedUpEvent.UserId}"),
            Data: userSignedUpEvent
        );
        var bookId = Guid.CreateVersion7();
        var bookRegistered = new BookRegisteredEventV1(
            bookId,
            "The Great Book",
            "John Doe"
        );
        var bookRegisteredCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookRegistered.BookId}"),
            Data: bookRegistered
        );
        await eventStore.StoreEvents(
            [userSignedUpEventCandidate, bookRegisteredCandidate],
            [new IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
            TestContext.Current.CancellationToken
        );

        var bookCheckedOut = new BookCheckedOutEventV1(
            bookId,
            userId
        );
        var bookCheckedOutCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookCheckedOut.BookId}"),
            Data: bookCheckedOut
        );

        await PauseEventSourcingDbContainer(TestContext.Current.CancellationToken);
        _ = Task.Run(
            async () =>
            {
                await Task.Delay(1000);
                await UnpauseEventSourcingDbContainer(TestContext.Current.CancellationToken);
            }, TestContext.Current.CancellationToken
        );

        // This will be retried once after 2000ms due to the
        // delegating handler configured in the test setup
        await eventStore.StoreEvents(
            [bookCheckedOutCandidate],
            cancellationToken: TestContext.Current.CancellationToken
        );

        // This will be retried according to the retry policy
        // configured in the appsettings
        await WaitForProjections(2);
        var checkpointStore = Get<ICheckpointStore>();

        var checkpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        checkpoint.EventId.Should().Be(2);
    }
}
