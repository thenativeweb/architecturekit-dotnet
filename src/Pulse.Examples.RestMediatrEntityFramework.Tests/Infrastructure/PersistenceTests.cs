using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Events;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Utils;
using Xunit;

namespace Pulse.Examples.RestMediatrEntityFramework.Tests.Infrastructure;

public class PersistenceTests
{
  [Fact]
  public async Task BookPersistence()
  {
    var connection = new SqliteConnection("DataSource=database.db");
    connection.Open();

    var options = new DbContextOptionsBuilder<ExampleDbContext>()
      .UseSqlite(connection)
      .Options;

    await using var dbContext = new ExampleDbContext(options);
    await dbContext.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

    var collectionRepository = new CollectionRepository<Book, Guid>(dbContext);

    var bookRegisteredEvent = new BookRegisteredEventV1(
      Guid.NewGuid(),
      "Test Book",
      "Test Author"
    );
    var @event = new EventDataBuilder()
      .WithData(bookRegisteredEvent)
      .Build();

    var book = new Book().Project(@event);

    await collectionRepository.Upsert(book, TestContext.Current.CancellationToken);

    var retrievedBook = await collectionRepository.GetById(book.Id, TestContext.Current.CancellationToken);

    retrievedBook.Should().BeEquivalentTo(book);
  }
}
