using System;
using System.Threading.Tasks;
using ArchitectureKit.Tests;
using EventSourcingDb;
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

    // CI runs the tests against both the latest and the preview image of EventSourcingDB, and
    // passes the tag in from the outside.
    private static string GetImageTag()
    {
        var imageTag = Environment.GetEnvironmentVariable("EVENTSOURCINGDB_IMAGE_TAG");

        return string.IsNullOrWhiteSpace(imageTag) ? DefaultImageTag : imageTag;
    }
}
