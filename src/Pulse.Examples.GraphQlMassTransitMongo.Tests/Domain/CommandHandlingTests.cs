using FluentAssertions;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Tests.TestSetup;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace Pulse.Examples.GraphQlMassTransitMongo.Tests.Application;

public class CommandHandlingTests(
    ITestOutputHelper testOutputHelper,
    ApplicationFixture fixture
) : TestBed<ApplicationFixture>(testOutputHelper, fixture)
{
    [Fact]
    public async Task RegisterBookCommandHandling()
    {
        var harness = await _fixture.StartTestHarness(testOutputHelper);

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
