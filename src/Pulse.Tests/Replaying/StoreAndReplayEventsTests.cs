using FluentAssertions;
using Pulse.Store;
using Pulse.Tests.TestDomain;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestDomain.State;
using Pulse.Tests.TestSetup;
using Pulse.Utils;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.Replaying;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class StoreAndReplayEventsTests(
    ITestOutputHelper testOutputHelper,
    Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
    [Fact, TestSequence(1)]
    public async Task StoreAndReplayEventsIntoUniqueState()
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
            [new IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
            TestContext.Current.CancellationToken
        );

        events.First().Id.Should().Be(0);
        events.First().Type.Should().Be(EventTypeHelper.GetTypeFor<BookRegisteredEventV1>());
        events.First().Data.Should().Be(bookRegistered);
        events.First().SignatureVerified.Should().Be(true);

        var userId = Guid.CreateVersion7();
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

        var states = await eventStore.Replay<BookState, Guid>(
            new Subject($"/books/{bookId}"),
            TestContext.Current.CancellationToken
        ).ToListAsync(TestContext.Current.CancellationToken);

        states.Count.Should().Be(2);

        var currentState = states.Last();
        currentState.Id.Should().Be(bookId);
        currentState.Status.Should().Be(BookStatus.Reserved);
        currentState.UserId.Should().Be(bookReserved.UserId);
        currentState.Author.Should().Be(bookRegistered.Author);
        currentState.Title.Should().Be(bookRegistered.Title);

        var book = await eventStore.ReplayToCurrentState<BookState, Guid>(
            new Subject($"/books/{bookId}"),
            TestContext.Current.CancellationToken
        );

        book.Should().BeEquivalentTo(currentState);
    }

    [Fact, TestSequence(2)]
    public async Task StoreAndReplayEventsIntoState()
    {
        var eventStore = fixture.Get<IEventStore>(testOutputHelper);

        IEnumerable<UserSignedUpEventV1> userSignedUpEvents =
        [
            new(
                Guid.CreateVersion7(),
                "Alice",
                "alice@example.com"
            ),
            new(
                Guid.CreateVersion7(),
                "Bob",
                "bob@example.com"
            )
        ];

        var userSignedUpEventCandidates = userSignedUpEvents
            .Select(e =>
                new EventCandidate(
                    Subject: new Subject($"/users/{e.UserId}"),
                    Data: e
                )
            );
        foreach (var candidate in userSignedUpEventCandidates)
        {
            await eventStore.StoreEvents(
                [candidate],
                [new IsSubjectPristinePrecondition(candidate.Subject)],
                TestContext.Current.CancellationToken
            );
        }

        var userSignedUpEventType = EventTypeHelper.GetTypeFor<UserSignedUpEventV1>();
        var uniqueUserEmailState = await eventStore.ReplayToCurrentState<UniqueUserEmailState>(
            $"FROM e IN events WHERE e.type == \"{userSignedUpEventType}\" PROJECT INTO e",
            TestContext.Current.CancellationToken
        );

        uniqueUserEmailState.Emails.Count.Should().Be(2);
        uniqueUserEmailState.Event.Id.Should().Be(3); // The events from the first test in the sequence also count

        var charlieSignedUpEvent = new UserSignedUpEventV1(
            Guid.CreateVersion7(),
            "Charlie",
            "charlie@example.com"
        );
        var charlieSignedUpEventCandidate = new EventCandidate(
            Subject: new Subject($"/users/{charlieSignedUpEvent.UserId}"),
            Data: charlieSignedUpEvent
        );

        await eventStore.StoreEvents(
            [charlieSignedUpEventCandidate],
            [
                new IsSubjectPristinePrecondition(charlieSignedUpEventCandidate.Subject),
                new AreEventTypesOnEventIdPrecondition([typeof(UserSignedUpEventV1)], uniqueUserEmailState.Event.Id)
            ],
            TestContext.Current.CancellationToken
        );

        var charlieSignsUpAgain = () => eventStore.StoreEvents(
            [charlieSignedUpEventCandidate],
            [
                new IsSubjectPristinePrecondition(charlieSignedUpEventCandidate.Subject),
                new AreEventTypesOnEventIdPrecondition([typeof(UserSignedUpEventV1)], uniqueUserEmailState.Event.Id)
            ],
            TestContext.Current.CancellationToken
        );

        await charlieSignsUpAgain.Should().ThrowAsync<Exception>();
    }
}
