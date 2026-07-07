using System.Threading.Tasks;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Tests.Domain;

public class CommandHandlingTests(
    ITestOutputHelper testOutputHelper,
    ApplicationFixture fixture
) : TestBed<ApplicationFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisterBookCommandHandling()
    {
        var harness = await _fixture.StartTestHarness(_testOutputHelper);

        var client = harness.Provider.GetRequiredService<IRequestClient<RegisterBookCommand>>();
        var command = new RegisterBookCommand(
            "Test Book",
            "Test Author"
        );
        var response = await client.GetResponse<RegisterBookCommandResult>(
            command,
            TestContext.Current.CancellationToken
        );

        response.Message.BookId.Should().NotBeEmpty();
    }
}
