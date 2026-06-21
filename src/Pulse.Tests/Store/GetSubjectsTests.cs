using FluentAssertions;
using Pulse.Store;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestSetup;
using Xunit;

namespace Pulse.Tests.Store;

public class GetSubjectsTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public async Task GetSubjects()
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
