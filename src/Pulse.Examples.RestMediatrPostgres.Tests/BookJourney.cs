using System.Net;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Pulse.Examples.RestMediatrPostgres.Api.Books.Dtos;
using Pulse.Examples.RestMediatrPostgres.Domain;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using Pulse.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;
using Pulse.Examples.RestMediatrPostgres.Tests.TestSetup;
using Pulse.Utils;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrPostgres.Tests;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class BookJourney(
    ITestOutputHelper testOutputHelper,
    ApiFixture fixture
) : TestBed<ApiFixture>(testOutputHelper, fixture)
{
    [Fact, TestSequence(1)]
    public async Task NoBooksAvailableInitially()
    {
        var response = await fixture.Client.GetAsync(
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

        var response = await fixture.Client.PostAsync(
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
        await fixture.WaitForProjections();

        var getBooksResponse = await fixture.Client.GetAsync(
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

        var checkOutBookResponse = await fixture.Client.PostAsync(
            "/books/checkout",
            request,
            TestContext.Current.CancellationToken
        );

        checkOutBookResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact, TestSequence(4)]
    public async Task StatusIsCheckedOut()
    {
        await fixture.WaitForProjections();

        var response = await fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var books = await response.GetContent<IReadOnlyCollection<BookDto>>(TestContext.Current.CancellationToken);

        books.First().Status.Should().Be(BookStatus.CheckedOut);
    }
}
