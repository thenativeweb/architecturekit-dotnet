using System;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.LibraryDomain.Projections;
using Pulse.Store;
using Pulse.Tests.Repositories;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Abstractions;

namespace Pulse.Tests.Projecting;

public class ProjectionsTests : IClassFixture<Fixture>
{
    private readonly ITestOutputHelper _testOutputHelper;
    private readonly Fixture _fixture;

    public ProjectionsTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
    )
    {
        _testOutputHelper = testOutputHelper;
        _fixture = fixture;
    }

    [Fact]
    public async Task Projections()
    {
        var eventStore = _fixture.Get<IEventStore>(_testOutputHelper);
        var userBookHistoryRepo = _fixture.Get<InMemoryCollectionProjectionRepository<UserBookHistory, Guid>>(_testOutputHelper);
        var libraryStatsRepo = _fixture.Get<InMemoryInstanceProjectionRepository<LibraryStats>>(_testOutputHelper);

        await _fixture.StartObserver(_testOutputHelper);

        var bookId = Guid.NewGuid();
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

        await _fixture.WaitForProjections();

        var userBookHistory = await userBookHistoryRepo.GetById(userId);
        userBookHistory.Should().NotBeNull();
        userBookHistory.State.Id.Should().Be(userId);
        userBookHistory.State.CheckedOutBooksCount.Should().Be(1);


        var libraryStats = await libraryStatsRepo.GetIfExisting();
        libraryStats!.State.TotalBooksAvailable.Should().Be(0);
        libraryStats.State.TotalBooksCheckedOut.Should().Be(1);

        var bookReturned = new BookReturnedEventV1(
            bookId,
            userId
        );
        var bookReturnedCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookReturned.BookId}"),
            Data: bookReturned
        );
        await eventStore.StoreEvents(
            [bookReturnedCandidate],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await _fixture.WaitForProjections();

        userBookHistory = await userBookHistoryRepo.GetById(userId);

        userBookHistory.State.CheckedOutBooksCount.Should().Be(0);

        libraryStats = await libraryStatsRepo.GetIfExisting();
        libraryStats!.State.TotalBooksAvailable.Should().Be(1);
        libraryStats.State.TotalBooksCheckedOut.Should().Be(0);
        libraryStats.EventMetadata.Id.Should().Be(2);
    }
}
