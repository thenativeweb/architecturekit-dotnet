using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Api.Books;
using EventSourcingKit.Examples.RestMediatrPostgres.Api.Books.Dtos;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using EventSourcingKit.Utils;
using FluentAssertions;
using Xunit;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests.Api;

public class SerializationTests
{
    [Fact]
    public async Task JsonSerializationWorksForBookProjection()
    {
        var bookId = Guid.NewGuid();
        var bookRegisteredEventData = new BookRegisteredEventV1(
            bookId,
            "Brave New World",
            "Aldous Huxley"
        );
        var bookRegisteredEvent = new EventBuilder()
            .WithData(bookRegisteredEventData)
            .Build();
        var book = new Book
        {
            Id = bookRegisteredEventData.BookId,
            Author = bookRegisteredEventData.Author,
            Title = bookRegisteredEventData.Title,
            EventMetadata = bookRegisteredEvent
        }.ToDto();

        var json = JsonSerializer.Serialize(book);

        using var singleBookJsonStream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var deserializedBook = (await JsonSerializer.DeserializeAsync<BookDto>(
            singleBookJsonStream,
            cancellationToken: TestContext.Current.CancellationToken
        ))!;

        deserializedBook.Id.Should().Be(bookId);
        deserializedBook.Author.Should().Be(bookRegisteredEventData.Author);
        deserializedBook.Title.Should().Be(bookRegisteredEventData.Title);

        var books = new List<BookDto> { book };
        var jsonArray = JsonSerializer.Serialize(books);

        using var bookArrayJsonStream = new MemoryStream(Encoding.UTF8.GetBytes(jsonArray));

        var deserializedBooks = (await JsonSerializer.DeserializeAsync<IReadOnlyCollection<BookDto>>(
            bookArrayJsonStream,
            cancellationToken: TestContext.Current.CancellationToken
        ))!;

        deserializedBooks.Count.Should().Be(1);
        deserializedBooks.First().Id.Should().Be(bookId);
        deserializedBooks.First().Author.Should().Be(bookRegisteredEventData.Author);
        deserializedBooks.First().Title.Should().Be(bookRegisteredEventData.Title);
    }
}

