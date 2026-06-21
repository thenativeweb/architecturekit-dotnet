using FluentAssertions;
using EventSourcingKit.Defaults;
using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestDomain.Projections.Search;
using EventSourcingKit.Tests.TestDomain.Projections.Stats;
using EventSourcingKit.Tests.TestDomain.Projections.UserBookHistory;
using EventSourcingKit.Tests.TestDomain.Projectors;
using EventSourcingKit.Tests.TestSetup;
using Xunit;

namespace EventSourcingKit.Tests.Projecting;

public class ProjectionsTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public async Task Projections()
    {
        var eventStore = Get<IEventStore>();
        var userBookHistoryRepo = Get<IProjectionRepository<UserBookHistory, Guid>>();
        var bookRepo = Get<IProjectionRepository<Book, Guid>>();
        var libraryStatsRepo = Get<InMemoryProjectionRepository<LibraryStats, string>>();

        await StartObserver();

        var bookId = Guid.CreateVersion7();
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
        var bookRegisteredEvent = new BookRegisteredEventV1(
            bookId,
            "The Great Book",
            "John Doe"
        );
        var bookRegisteredEventCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookRegisteredEvent.BookId}"),
            Data: bookRegisteredEvent
        );
        await eventStore.StoreEvents(
            [userSignedUpEventCandidate, bookRegisteredEventCandidate],
            [new IsSubjectPristinePrecondition(bookRegisteredEventCandidate.Subject)],
            TestContext.Current.CancellationToken
        );

        await WaitForProjections(1);

        var book = await bookRepo.GetById(bookId, TestContext.Current.CancellationToken);
        book.Should().NotBeNull();
        book.Author.Should().Be(bookRegisteredEvent.Author);
        book.Title.Should().Be(bookRegisteredEvent.Title);

        var bookCheckedOutEvent = new BookCheckedOutEventV1(
            bookId,
            userId
        );
        var bookCheckedOutEventCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookCheckedOutEvent.BookId}"),
            Data: bookCheckedOutEvent
        );
        await eventStore.StoreEvents(
            [bookCheckedOutEventCandidate],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await WaitForProjections(2);

        var userBookHistory = await userBookHistoryRepo.GetById(userId, TestContext.Current.CancellationToken);
        userBookHistory.Should().NotBeNull();
        userBookHistory.Id.Should().Be(userId);
        userBookHistory.CheckedOutBooksCount.Should().Be(1);
        userBookHistory.DueDates.First().Key.Should().Be(bookId);
        userBookHistory.DueDates.First().Value.Should().BeAfter(DateTime.UtcNow.AddDays(DueDatePolicy.Days));

        var libraryStats = await libraryStatsRepo.GetById("stats", TestContext.Current.CancellationToken);
        libraryStats.TotalBooksAvailable.Should().Be(0);
        libraryStats.TotalBooksCheckedOut.Should().Be(1);

        var bookReturnedEvent = new BookReturnedEventV1(
            bookId,
            userId
        );
        var bookReturnedEventCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookReturnedEvent.BookId}"),
            Data: bookReturnedEvent
        );
        await eventStore.StoreEvents(
            [bookReturnedEventCandidate],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await WaitForProjections(3);

        userBookHistory = await userBookHistoryRepo.GetById(userId, TestContext.Current.CancellationToken);

        userBookHistory.CheckedOutBooksCount.Should().Be(0);

        libraryStats = await libraryStatsRepo.GetById("stats", TestContext.Current.CancellationToken);
        libraryStats.TotalBooksAvailable.Should().Be(1);
        libraryStats.TotalBooksCheckedOut.Should().Be(0);
        libraryStats.EventMetadata.Id.Should().Be(3);

        var customProjector = Get<CustomProjector>();
        customProjector.EventMetadata.Count.Should().Be(4);
    }
}
