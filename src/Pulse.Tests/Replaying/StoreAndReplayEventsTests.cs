using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain;
using Pulse.LibraryDomain.Events;
using Pulse.LibraryDomain.Models;
using Pulse.Replaying;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.Replaying;

public class StoreAndReplayEventsTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
        [Fact]
        public async Task StoreAndReplayEvents()
        {
            var eventStore = fixture.Get<IEventStore>(testOutputHelper);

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
            var events = await eventStore.StoreEvents(
                [bookRegisteredCandidate],
                [Precondition.IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
                TestContext.Current.CancellationToken
            );

            events.First().Id.Should().Be(0);
            events.First().Type.Should().Be(EventTypeHelper.GetTypeFor<BookRegisteredEventV1>());
            events.First().Data.Should().Be(bookRegistered);
            events.First().Integrity.SignatureVerified.Should().Be(true);

            var userId = Guid.NewGuid();
            var bookReserved = new BookReservedEventV1(
                bookId,
                userId
            );
            var bookReservedCandidate = new EventCandidate(
                Subject: new Subject($"/books/{bookReserved.BookId}"),
                Data: bookReserved
            );
            await eventStore.StoreEvents(
                [bookReservedCandidate],
                cancellationToken: TestContext.Current.CancellationToken
            );

            var replayService = fixture.Get<IReplayService<Book>>(testOutputHelper);

            var auditTrail = await replayService.GetAuditTrail(
                new Subject($"/books/{bookId}"),
                TestContext.Current.CancellationToken
            );

            auditTrail.Count.Should().Be(2);
            auditTrail.CurrentState.Id.Should().Be(bookId);
            auditTrail.CurrentState.State.Should().Be(BookState.Reserved);
            auditTrail.CurrentState.UserId.Should().Be(bookReserved.UserId);
            auditTrail.CurrentState.Author.Should().Be(bookRegistered.Author);
            auditTrail.CurrentState.Title.Should().Be(bookRegistered.Title);

            var book = await replayService.GetCurrentState(
                new Subject($"/books/{bookId}"),
                TestContext.Current.CancellationToken
            );

            book.Should().Be(auditTrail.CurrentState);
        }
}
