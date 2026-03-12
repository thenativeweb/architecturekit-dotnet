using FluentAssertions;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;
using Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using Pulse.Projecting;
using Pulse.Utils;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.Infrastructure;

public class PersistenceTests(
    ITestOutputHelper testOutputHelper,
    DbFixture fixture
) : TestBed<DbFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task BookPersistence()
    {
        var projectionDataStore = fixture.Get<IProjectionDataStore<Book, Guid>>(testOutputHelper);

        var bookRegisteredEvent = new BookRegisteredEventV1(
            Guid.NewGuid(),
            "Test Book",
            "Test Author"
        );
        var @event = new EventBuilder()
            .WithData(bookRegisteredEvent)
            .Build();

        var book = new Book
        {
            Id = bookRegisteredEvent.BookId,
            Author = bookRegisteredEvent.Author,
            Title = bookRegisteredEvent.Title,
            EventMetadata = @event
        };

        await projectionDataStore.Update(book, TestContext.Current.CancellationToken);

        var projectionRepository = fixture.Get<IProjectionRepository<Book, Guid>>(testOutputHelper);

        var retrievedBook = await projectionRepository.GetById(book.Id, TestContext.Current.CancellationToken);

        retrievedBook.Id.Should().Be(book.Id);
        retrievedBook.Author.Should().Be(book.Author);
        retrievedBook.Title.Should().Be(book.Title);
        retrievedBook.EventMetadata.Id.Should().Be(book.EventMetadata.Id);
    }
}
