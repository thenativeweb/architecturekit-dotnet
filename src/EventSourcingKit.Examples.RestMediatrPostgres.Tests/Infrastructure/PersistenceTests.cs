using System;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;
using EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;
using EventSourcingKit.Projecting;
using EventSourcingKit.Utils;
using FluentAssertions;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.Infrastructure;

public class PersistenceTests(
    ITestOutputHelper testOutputHelper,
    DbFixture fixture
) : TestBed<DbFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task BookPersistence()
    {
        var dbContext = _fixture.Get<PostgreSqlDbContext>(_testOutputHelper);
        await dbContext.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        var projectionDataStore = _fixture.Get<IProjectionDataStore<Book, Guid>>(_testOutputHelper);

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

        await projectionDataStore.Create(book, TestContext.Current.CancellationToken);

        var projectionRepository = _fixture.Get<IProjectionRepository<Book, Guid>>(_testOutputHelper);

        var retrievedBook = await projectionRepository.GetById(book.Id, TestContext.Current.CancellationToken);

        retrievedBook.Id.Should().Be(book.Id);
        retrievedBook.Author.Should().Be(book.Author);
        retrievedBook.Title.Should().Be(book.Title);
        retrievedBook.EventMetadata.Id.Should().Be(book.EventMetadata.Id);
    }
}
