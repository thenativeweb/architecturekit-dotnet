using FluentAssertions;
using Microsoft.Extensions.Options;
using Pulse.Tests.TestSetup;
using Xunit;

namespace Pulse.Tests;

public class PulseOptionsTests(
    ITestOutputHelper testOutputHelper
) : TestBase(testOutputHelper)
{
    [Fact]
    public void ParsesAppsettingsCorrectly()
    {
        var options = Get<IOptions<PulseOptions>>().Value;

        options.Source.Should().Be("https://tests.pulse.de");
        options.EventVerificationPolicy.Should().Be(EventVerificationPolicy.VerifySignature);
        options.PublicKeyFilePath.Should().Be("./public-key.pem");
        options.RequireEvents.Should().BeTrue();
        options.RequireSchemasForAllEvents.Should().BeFalse();
        options.AutoRegisterEventSchemas.Should().BeTrue();
        options.ObservationRetryPolicy.MaxRetryAttempts.Should().Be(3);
        options.ObservationRetryPolicy.InitialDelayInMs.Should().Be(2000);
        options.ObservationRetryPolicy.BackOffFactor.Should().Be(1);
        options.ObservationRetryPolicy.MaxDelayInMs.Should().Be(10000);
    }
}
