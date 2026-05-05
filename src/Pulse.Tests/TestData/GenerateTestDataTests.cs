using Pulse.Store;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Tests.TestData;

/// <summary>
///     This test generates a set of test data in the event store that can be used
///     for development and testing purposes, e.g. testing the ESDB MCP server.
///
///     Use the docker compose file to start the containers beforehand.
/// </summary>
public class GenerateTestDataTests(
    ITestOutputHelper testOutputHelper,
    StaticContainerFixture fixture
) : TestBed<StaticContainerFixture>(testOutputHelper, fixture)
{
    [Fact(Skip = "Run this locally on demand")]
    public async Task GenerateTestData()
    {
        var eventStore = fixture.Get<IEventStore>(testOutputHelper);
        var registrar = fixture.Get<IEventSchemaRegistrar>(testOutputHelper);
        await registrar.RegisterEventSchemasIfApplicable(TestContext.Current.CancellationToken);

        var users = new[]
        {
            (Id: Guid.CreateVersion7(), Name: "Alice Johnson", Email: "alice@example.com"),
            (Id: Guid.CreateVersion7(), Name: "Bob Smith", Email: "bob@example.com"),
            (Id: Guid.CreateVersion7(), Name: "Carol Williams", Email: "carol@example.com")
        };

        // Sign up all users
        foreach (var user in users)
        {
            var userSignedUp = new UserSignedUpEventV1(user.Id, user.Name, user.Email);
            await eventStore.StoreEvents(
                [new EventCandidate(new Subject($"/users/{user.Id}"), userSignedUp)],
                cancellationToken: TestContext.Current.CancellationToken
            );
        }

        testOutputHelper.WriteLine($"Created {users.Length} users");

        var books = new[]
        {
            (Id: Guid.CreateVersion7(), Title: "The Art of Event Sourcing", Author: "Martin Fowler"),
            (Id: Guid.CreateVersion7(), Title: "Domain-Driven Design", Author: "Eric Evans"),
            (Id: Guid.CreateVersion7(), Title: "Clean Architecture", Author: "Robert C. Martin"),
            (Id: Guid.CreateVersion7(), Title: "Designing Data-Intensive Applications", Author: "Martin Kleppmann"),
            (Id: Guid.CreateVersion7(), Title: "Building Microservices", Author: "Sam Newman")
        };

        foreach (var book in books)
        {
            var bookRegistered = new BookRegisteredEventV1(book.Id, book.Title, book.Author);
            await eventStore.StoreEvents(
                [new EventCandidate(new Subject($"/books/{book.Id}"), bookRegistered)],
                cancellationToken: TestContext.Current.CancellationToken
            );
        }

        testOutputHelper.WriteLine($"Registered {books.Length} books");

        // Book 1: Reserved by Alice
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[0].Id}"), new BookReservedEventV1(books[0].Id, users[0].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        testOutputHelper.WriteLine($"Book '{books[0].Title}' reserved by Alice");

        // Book 2: Reserved, then checked out by Bob
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[1].Id}"), new BookReservedEventV1(books[1].Id, users[1].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Task.Delay(500, TestContext.Current.CancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[1].Id}"), new BookCheckedOutEventV1(books[1].Id, users[1].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        testOutputHelper.WriteLine($"Book '{books[1].Title}' reserved and checked out by Bob");

        // Book 3: Reserved, checked out, and returned by Carol
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookReservedEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Task.Delay(500, TestContext.Current.CancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookCheckedOutEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Task.Delay(1000, TestContext.Current.CancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookReturnedEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        testOutputHelper.WriteLine($"Book '{books[2].Title}' reserved, checked out, and returned by Carol");

        await Task.Delay(500, TestContext.Current.CancellationToken);

        // Book 4: Reserved by Alice, checked out, and returned
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookReservedEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Task.Delay(500, TestContext.Current.CancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookCheckedOutEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookReturnedEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: TestContext.Current.CancellationToken
        );
        testOutputHelper.WriteLine($"Book '{books[3].Title}' reserved, checked out, and returned by Alice");

        // Book 5: Stays available (no operations)
        testOutputHelper.WriteLine($"Book '{books[4].Title}' remains available");

        testOutputHelper.WriteLine("\n=== Test Data Generation Complete ===");
        testOutputHelper.WriteLine("Summary:");
        testOutputHelper.WriteLine($"- {users.Length} users created");
        testOutputHelper.WriteLine($"- {books.Length} books registered");
        testOutputHelper.WriteLine($"- Book 1: Reserved by Alice");
        testOutputHelper.WriteLine($"- Book 2: Checked out by Bob");
        testOutputHelper.WriteLine($"- Book 3: Returned by Carol (complete cycle)");
        testOutputHelper.WriteLine($"- Book 4: Returned by Alice (complete cycle)");
        testOutputHelper.WriteLine($"- Book 5: Available");
    }
}
