using System.Net;
using System.Net.Mime;
using System.Text;
using FluentAssertions;
using Pulse.Examples.RestMediatrEntityFramework.Tests.TestSetup;
using Pulse.Utils;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.RestMediatrEntityFramework.Tests;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class BookJourney(
  ITestOutputHelper testOutputHelper,
  Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
  [Fact, TestSequence(1)]
  public async Task NoBooksAvailableInitially()
  {
    var response = await fixture.Client.GetAsync("/books");

    response.StatusCode.Should().Be(HttpStatusCode.OK);
  }

  [Fact, TestSequence(2)]
  public async Task RegisterBookReturnsBookId()
  {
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

    id.Should().NotBeEmpty();
  }

  [Fact, TestSequence(3)]
  public async Task RegisteredBookIsAvailable()
  {
    await fixture.WaitForProjections();

    var response = await fixture.Client.GetAsync("/books");

    response.StatusCode.Should().Be(HttpStatusCode.OK);

    var book = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

    book.Should().Contain("The Great Gatsby");
  }
}
