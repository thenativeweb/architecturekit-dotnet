using System.Threading.Tasks;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using EventSourcingKit.Utils;
using FluentAssertions;
using StrawberryShake;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests;

[TestCaseOrderer(typeof(SequenceOrderer))]
public class BookJourney(
    ITestOutputHelper testOutputHelper,
    ApiFixture fixture
) : TestBed<ApiFixture>(testOutputHelper, fixture)
{
    private readonly IGraphQlClient _client = fixture.Get<IGraphQlClient>(testOutputHelper);

    [Fact, TestSequence(1)]
    public async Task NoBooksAvailableInitially()
    {
        var result = await _client.GetBooks.ExecuteAsync(TestContext.Current.CancellationToken);
        result.EnsureNoErrors();

        result.Data!.GetBooks.Should().BeEmpty();
    }
}
