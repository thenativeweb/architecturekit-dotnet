using ConsoleAppFramework;
using Microsoft.Extensions.Logging;
using Pulse.Examples.Cli.Events;
using Pulse.Store;

namespace Pulse.Examples.Cli.Commands;

/// <summary>
///     Generates a set of test data in the event store that can be used
///     for development and testing purposes, e.g. testing the ESDB MCP server.
///
///     Use the docker compose file to start the containers beforehand.
/// </summary>
public class GenerateTestDataCommand(
    IEventStore eventStore,
    IEventSchemaRegistrar registrar,
    ILogger<GenerateTestDataCommand> logger
)
{
    /// <summary>Generate test data (users, books, reservations, checkouts, returns).</summary>
    [Command("generate-testdata")]
    public async Task GenerateTestData(CancellationToken cancellationToken)
    {
        await registrar.RegisterEventSchemasIfApplicable(cancellationToken);

        var users = new[]
        {
            (Id: Guid.CreateVersion7(), Name: "Alice Johnson", Email: "alice@example.com"),
            (Id: Guid.CreateVersion7(), Name: "Bob Smith", Email: "bob@example.com"),
            (Id: Guid.CreateVersion7(), Name: "Carol Williams", Email: "carol@example.com")
        };

        foreach (var user in users)
        {
            var userSignedUp = new UserSignedUpEventV1(user.Id, user.Name, user.Email);
            await eventStore.StoreEvents(
                [new EventCandidate(new Subject($"/users/{user.Id}"), userSignedUp)],
                cancellationToken: cancellationToken
            );
        }

        logger.LogInformation("Created {Count} users", users.Length);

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
                cancellationToken: cancellationToken
            );
        }

        logger.LogInformation("Registered {Count} books", books.Length);

        // Book 1: Reserved by Alice
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[0].Id}"), new BookReservedEventV1(books[0].Id, users[0].Id)
                )
            ],
            cancellationToken: cancellationToken
        );
        logger.LogInformation("Book '{Title}' reserved by Alice", books[0].Title);

        // Book 2: Reserved, then checked out by Bob
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[1].Id}"), new BookReservedEventV1(books[1].Id, users[1].Id)
                )
            ],
            cancellationToken: cancellationToken
        );

        await Task.Delay(500, cancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[1].Id}"), new BookCheckedOutEventV1(books[1].Id, users[1].Id)
                )
            ],
            cancellationToken: cancellationToken
        );
        logger.LogInformation("Book '{Title}' reserved and checked out by Bob", books[1].Title);

        // Book 3: Reserved, checked out, and returned by Carol
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookReservedEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: cancellationToken
        );

        await Task.Delay(500, cancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookCheckedOutEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: cancellationToken
        );

        await Task.Delay(1000, cancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[2].Id}"), new BookReturnedEventV1(books[2].Id, users[2].Id)
                )
            ],
            cancellationToken: cancellationToken
        );
        logger.LogInformation("Book '{Title}' reserved, checked out, and returned by Carol", books[2].Title);

        await Task.Delay(500, cancellationToken);

        // Book 4: Reserved by Alice, checked out, and returned
        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookReservedEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: cancellationToken
        );

        await Task.Delay(500, cancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookCheckedOutEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: cancellationToken
        );

        await Task.Delay(2000, cancellationToken);

        await eventStore.StoreEvents(
            [
                new EventCandidate(
                    new Subject($"/books/{books[3].Id}"), new BookReturnedEventV1(books[3].Id, users[0].Id)
                )
            ],
            cancellationToken: cancellationToken
        );
        logger.LogInformation("Book '{Title}' reserved, checked out, and returned by Alice", books[3].Title);

        // Book 5: Stays available (no operations)
        logger.LogInformation("Book '{Title}' remains available", books[4].Title);

        logger.LogInformation("=== Test Data Generation Complete ===");
        logger.LogInformation("Summary:");
        logger.LogInformation("- {Count} users created", users.Length);
        logger.LogInformation("- {Count} books registered", books.Length);
        logger.LogInformation("- Book 1: Reserved by Alice");
        logger.LogInformation("- Book 2: Checked out by Bob");
        logger.LogInformation("- Book 3: Returned by Carol (complete cycle)");
        logger.LogInformation("- Book 4: Returned by Alice (complete cycle)");
        logger.LogInformation("- Book 5: Available");
    }
}
