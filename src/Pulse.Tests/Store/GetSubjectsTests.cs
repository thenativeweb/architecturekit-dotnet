using EventSourcingDb.Types;
using FluentAssertions;
using Pulse.LibraryDomain.Events;
using Pulse.Store;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.Store;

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
