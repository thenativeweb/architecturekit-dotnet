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

public class BookJourney(
    ITestOutputHelper testOutputHelper,
    ApiFixture fixture
) : TestBed<ApiFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisteringABookMakesItAvailableAndCheckingItOutChangesItsStatus()
    {
        var catalogResponse = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        catalogResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var catalog = await catalogResponse.GetContent<IReadOnlyCollection<Book>>(
            TestContext.Current.CancellationToken
        );

        catalog.Should().BeEmpty("no book has been registered yet");

        var registerBookCommand = new RegisterBookCommand(
            Title: "The Great Gatsby",
            Author: "F. Scott Fitzgerald"
        );
        var registerBookRequest = new StringContent(
            JsonSerializer.Serialize(registerBookCommand),
            Encoding.UTF8,
            MediaTypeNames.Application.Json
        );

        var registerBookResponse = await _fixture.Client.PostAsync(
            "/books/register",
            registerBookRequest,
            TestContext.Current.CancellationToken
        );

        registerBookResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var bookId = await registerBookResponse.GetContent<Guid>(
            TestContext.Current.CancellationToken
        );

        bookId.Should().NotBeEmpty("registering a book returns its id");

        await _fixture.WaitForProjections();

        var availableBooksResponse = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        availableBooksResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var availableBooks = await availableBooksResponse.GetContent<IReadOnlyCollection<BookDto>>(
            TestContext.Current.CancellationToken
        );

        availableBooks.Should().HaveCount(1, "the registered book reached the catalog projection");
        availableBooks.First().Title.Should().Be("The Great Gatsby");
        availableBooks.First().Status.Should().Be(BookStatus.Available);

        var checkOutBookCommand = new CheckOutBookCommand(
            BookId: availableBooks.First().Id,
            UserId: Guid.NewGuid()
        );
        var checkOutBookRequest = new StringContent(
            JsonSerializer.Serialize(checkOutBookCommand),
            Encoding.UTF8,
            MediaTypeNames.Application.Json
        );

        var checkOutBookResponse = await _fixture.Client.PostAsync(
            "/books/checkout",
            checkOutBookRequest,
            TestContext.Current.CancellationToken
        );

        checkOutBookResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        await _fixture.WaitForProjections();

        var checkedOutBooksResponse = await _fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        checkedOutBooksResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var checkedOutBooks = await checkedOutBooksResponse.GetContent<IReadOnlyCollection<BookDto>>(
            TestContext.Current.CancellationToken
        );

        checkedOutBooks.First().Status.Should().Be(
            BookStatus.CheckedOut,
            "checking the book out reached the catalog projection"
        );
    }
}
