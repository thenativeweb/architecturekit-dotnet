using System.Net;
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Pulse.Examples.RestMediatrPostgres.Api.Books.Dtos;
using Pulse.Examples.RestMediatrPostgres.Domain.ReadModel.Projections;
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
    public async Task RegisteredBookIsAvailable()
    {
        await fixture.WaitForProjections();

        var response = await fixture.Client.GetAsync(
            "/books",
            TestContext.Current.CancellationToken
        );

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var books = await response.GetContent<IReadOnlyCollection<BookDto>>(TestContext.Current.CancellationToken);

        books.Should().HaveCount(1);
        books.Should().Contain(book => book.Title == "The Great Gatsby");
    }
}
