using System;
using System.Text.Json;
using System.Threading.Tasks;
using ArchitectureKit.Tests;
using EventSourcingDb;
using EventSourcingDb.Types;
using Xunit;

[assembly: AssemblyFixture(typeof(DatabaseFixture))]

namespace ArchitectureKit.Tests;

// One database serves every test of the assembly, as in the Go and Rust ports, since starting a
// container per test would multiply the run time. The tests stay independent of each other by
// working on subjects and event types of their own (see UniqueNames).
public sealed class DatabaseFixture : IAsyncLifetime
{
    private const string DefaultImageTag = "latest";

    // The database signs the events it hands out, so that the tests of the signature verification
    // need no database of their own. Signing changes nothing else about the events.
    private readonly Container _container = new Container().WithImageTag(GetImageTag()).WithSigningKey();

    private IClient? _client;

    public IClient Client => _client ?? throw new InvalidOperationException("The database has not been started yet.");

    public Uri BaseUrl => _container.GetBaseUrl();

    public string ApiToken => _container.GetApiToken();

    // The key to verify the signatures of the database with, in the PKIX format.
    public byte[] VerificationKey => _container.GetVerificationKey();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _client = _container.GetClient();
    }

    public async ValueTask DisposeAsync()
    {
        await _container.StopAsync();
    }

    // Tells whether the database offers just the v1 API, such as EventSourcingDB 1.2.0, rather than
    // the v2 API, which tells more, for example which precondition did not hold. A database that
    // offers just the v1 API reports its errors without a code, so a write it refuses, here for a
    // malformed subject, tells which one it is. As in the Go and Rust ports, the tests that depend
    // on it expect what the database the tests run against offers.
    public async Task<bool> OffersJustTheV1ApiAsync()
    {
        var exception = await Assert.ThrowsAsync<DbApiException>(() => Client.WriteEventsAsync(
            [new EventCandidate("https://architecturekit.test", "malformed", UniqueNames.EventType("api-version"), JsonDocument.Parse("{}").RootElement)],
            token: TestContext.Current.CancellationToken));

        return string.IsNullOrEmpty(exception.Code);
    }

    // CI runs the tests against both the latest and the preview image of EventSourcingDB, and
    // passes the tag in from the outside.
    private static string GetImageTag()
    {
        var imageTag = Environment.GetEnvironmentVariable("EVENTSOURCINGDB_IMAGE_TAG");

        return string.IsNullOrWhiteSpace(imageTag) ? DefaultImageTag : imageTag;
    }
}
