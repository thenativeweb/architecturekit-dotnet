using System.Net;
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
  }
}
