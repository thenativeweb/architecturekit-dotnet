using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Api.Books.Dtos;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;
using EventSourcingKit.Examples.RestMediatrPostgres.Tests.TestSetup;
using EventSourcingKit.Utils;
using FluentAssertions;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Tests;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class BookJourney(
    ITestOutputHelper testOutputHelper,
    ApiFixture fixture
) : TestBed<ApiFixture>(testOutputHelper, fixture)
{
    [Fact, TestSequence(1)]
    public async Task NoBooksAvailableInitially()
    {
        var response = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var books = await response.GetContent<IReadOnlyCollection<Book>>(TestContext.Current.CancellationToken);

        books.Should().BeEmpty();
    }

    [Fact, TestSequence(2)]
    public async Task RegisterBookReturnsBookId()
    {
        var registerBookCommand = new RegisterBookCommand(
            Title: "The Great Gatsby",
            Author: "F. Scott Fitzgerald"
        );
        var request = new StringContent(
            JsonSerializer.Serialize(registerBookCommand),
            Encoding.UTF8,
            MediaTypeNames.Application.Json
        );

        var response = await _fixture.Client.PostAsync(
            "/books/register",
            request,
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var bookId = await response.GetContent<Guid>(TestContext.Current.CancellationToken);

        bookId.Should().NotBeEmpty();
    }

    [Fact, TestSequence(3)]
    public async Task RegisteredBookIsAvailableForCheckOut()
    {
        await _fixture.WaitForProjections();

        var getBooksResponse = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        getBooksResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var books = await getBooksResponse.GetContent<IReadOnlyCollection<BookDto>>(
            TestContext.Current.CancellationToken
        );

        books.Should().HaveCount(1);
        books.First().Title.Should().Be("The Great Gatsby");
        books.First().Status.Should().Be(BookStatus.Available);

        var checkOutBookCommand = new CheckOutBookCommand(
            BookId: books.First().Id,
            UserId: Guid.NewGuid()
        );
        var request = new StringContent(
            JsonSerializer.Serialize(checkOutBookCommand),
            Encoding.UTF8,
            MediaTypeNames.Application.Json
        );

        var checkOutBookResponse = await _fixture.Client.PostAsync(
            "/books/checkout",
            request,
            TestContext.Current.CancellationToken
        );

        checkOutBookResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact, TestSequence(4)]
    public async Task StatusIsCheckedOut()
    {
        await _fixture.WaitForProjections();

        var response = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var books = await response.GetContent<IReadOnlyCollection<BookDto>>(TestContext.Current.CancellationToken);

        books.First().Status.Should().Be(BookStatus.CheckedOut);
    }
}
