using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Tests.Store;

public class GetSubjectsTests(
    ITestOutputHelper testOutputHelper,
    Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task GetSubjects()
    {
        var eventStore = fixture.Get<IEventStore>(testOutputHelper);

        var bookRegistered = new BookRegisteredEventV1(
            Guid.CreateVersion7(),
            "The Great Book",
            "John Doe"
        );
        var bookRegisteredCandidate = new EventCandidate(
            Subject: new Subject($"/books/{bookRegistered.BookId}"),
            Data: bookRegistered
        );
        await eventStore.StoreEvent(
            bookRegisteredCandidate,
            [new IsSubjectPristinePrecondition(bookRegisteredCandidate.Subject)],
            TestContext.Current.CancellationToken
        );

        var subjects = await eventStore
            .GetSubjects(new Subject("/"), TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        subjects.Should().ContainSingle(s => s.ToString() == "/books");
    }
}
