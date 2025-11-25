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

public class GetSubjectsTests : IClassFixture<Fixture>
{
    private readonly ITestOutputHelper _testOutputHelper;
    private readonly Fixture _fixture;

    public GetSubjectsTests(
        ITestOutputHelper testOutputHelper,
        Fixture fixture
    )
    {
        _testOutputHelper = testOutputHelper;
        _fixture = fixture;
    }
    [Fact]
    public async Task GetSubjects()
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

        var subjects = await eventStore
            .GetSubjects(new Subject("/"), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        subjects.Should().ContainSingle(s => s.ToString() == "/books");
    }
}
