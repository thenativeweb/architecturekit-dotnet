using FluentAssertions;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Events;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Examples.RestMediatrEntityFramework.Tests.TestSetup;
using Pulse.Projecting;
using Pulse.Utils;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrEntityFramework.Tests.Infrastructure;

public class PersistenceTests(
    ITestOutputHelper testOutputHelper,
    DbFixture fixture
) : TestBed<DbFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task BookPersistence()
    {
        var dbContext = fixture.Get<ExampleDbContext>(testOutputHelper);
        await dbContext.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);

        var projectionDataStore = fixture.Get<ICollectionProjectionDataStore<Book, Guid>>(testOutputHelper);

        var bookRegisteredEvent = new BookRegisteredEventV1(
            Guid.NewGuid(),
            "Test Book",
            "Test Author"
        );
        var @event = new EventDataBuilder()
            .WithData(bookRegisteredEvent)
            .Build();

        var book = new Book().Project(@event);

        await projectionDataStore.Upsert(book, TestContext.Current.CancellationToken);

        var projectionRepository = fixture.Get<ICollectionProjectionRepository<Book, Guid>>(testOutputHelper);

        var retrievedBook = await projectionRepository.GetById(book.Id, TestContext.Current.CancellationToken);

        retrievedBook.Should().BeEquivalentTo(book);
    }
}

