using System;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.Observing;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Abstractions;

namespace Pulse.Tests.Observing;

public class ObservationTests : IClassFixture<Fixture>
{
    private readonly ITestOutputHelper _testOutputHelper;
    private readonly Fixture _fixture;

    public ObservationTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
    )
    {
        _testOutputHelper = testOutputHelper;
        _fixture = fixture;
    }
    [Fact]
    public async Task ObserveEvents()
    {
        var eventStore = _fixture.Get<IEventStore>(_testOutputHelper);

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
        var checkpointStore = _fixture.Get<ICheckpointStore>(_testOutputHelper);

        var checkpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        checkpoint.EventId.Should().Be(1);
    }
}
