using EventSourcingKit.Tests.TestSetup;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Microsoft.DependencyInjection.Abstracts;

namespace EventSourcingKit.Tests;

public class EventSourcingKitOptionsTests(
    ITestOutputHelper testOutputHelper,
    Fixture fixture
) : TestBed<Fixture>(testOutputHelper, fixture)
{
    [Fact]
    public void ParsesAppsettingsCorrectly()
    {
        var options = fixture.Get<IOptions<EventSourcingKitOptions>>(testOutputHelper).Value;

        options.Source.Should().Be("https://tests.eventsourcingkit.net");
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
