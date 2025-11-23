using System.Net;
using System.Net.Mime;
using System.Text;
using FluentAssertions;
using Pulse.Examples.RestMediatrEntityFramework.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrEntityFramework.Tests;

public class BookJourney(
  ITestOutputHelper testOutputHelper,
  Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
  [Fact]
  public async Task NoBooksAvailableInitially()
  {
    var response = await fixture.Client.GetAsync("/books");

    response.StatusCode.Should().Be(HttpStatusCode.OK);

    var foo = await fixture.Client.PostAsync(
      "/books/register",
      new StringContent(
        """
        {
          "title": "The Great Gatsby",
          "author": "F. Scott Fitzgerald"
        }
        """,
        Encoding.UTF8,
        MediaTypeNames.Application.Json
      )
    );
    foo.StatusCode.Should().Be(HttpStatusCode.OK);
    var idString = (await foo.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).Trim('"');
    var id = Guid.Parse(idString);

    await Task.Delay(200); // Wait for eventual consistency

    var getBookResponse = await fixture.Client.GetAsync($"/books/{id}");

    getBookResponse.StatusCode.Should().Be(HttpStatusCode.OK);
    var book = await getBookResponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    book.Should().Contain("The Great Gatsby");
  }
}
