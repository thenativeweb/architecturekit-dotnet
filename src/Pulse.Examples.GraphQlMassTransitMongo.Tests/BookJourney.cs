using FluentAssertions;
using Pulse.Examples.GraphQlMassTransitMongo.Tests.TestClient;
using Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using Pulse.Utils;
using StrawberryShake;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class BookJourney(
    ITestOutputHelper testOutputHelper,
    ApiFixture fixture
) : TestBed<ApiFixture>(testOutputHelper, fixture)
{
    private readonly IApiClient _client = fixture.Get<IApiClient>(testOutputHelper);

    [Fact, TestSequence(1)]
    public async Task NoBooksAvailableInitially()
    {
        var result = await _client.GetBooks.ExecuteAsync(TestContext.Current.CancellationToken);
        result.EnsureNoErrors();

        result.Data!.GetBooks.Should().BeEmpty();
    }
}
