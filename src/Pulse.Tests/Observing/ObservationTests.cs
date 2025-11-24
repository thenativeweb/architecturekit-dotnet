using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.Observing;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.Observing;

public class ObservationTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
        [Fact]
        public async Task ObserveEvents()
        {
            var eventStore = fixture.Get<IEventStore>(testOutputHelper);

            await fixture.StartObserver(testOutputHelper);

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
                [bookRegisteredCandidate],
                [Precondition.IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
                TestContext.Current.CancellationToken
            );

            var userId = Guid.NewGuid();
            var bookCheckedOut = new BookCheckedOutEventV1(
                bookId,
                userId
            );
            var bookCheckedOutCandidate = new EventCandidate(
                Subject: new Subject($"/books/{bookCheckedOut.BookId}"),
                Data: bookCheckedOut
            );
            await eventStore.StoreEvents(
                [bookCheckedOutCandidate],
                cancellationToken: TestContext.Current.CancellationToken
            );

            await fixture.WaitForProjections();
            var checkpointStore = fixture.Get<ICheckpointStore>(testOutputHelper);

            var checkpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
            checkpoint.EventId.Should().Be(1);
        }
}
