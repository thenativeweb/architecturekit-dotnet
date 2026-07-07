using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace EventSourcingKit.Tests.TestSetup;

// Each test gets its own EventSourcingDB container and service provider. xUnit
// instantiates the test class once per [Fact], so owning the fixture here (instead
// of sharing it via IClassFixture) gives every test a pristine, isolated database.
// That keeps database-global assertions such as the event id sequence deterministic.
public abstract class TestBase(
    ITestOutputHelper testOutputHelper
) : IAsyncLifetime
{
    private readonly Fixture _fixture = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync() => await _fixture.DisposeAsync();

    protected T Get<T>() => _fixture.Get<T>(testOutputHelper);

    protected Task StartObserver() => _fixture.StartObserver(testOutputHelper);

    protected Task WaitForProjections(uint expectedEventId) =>
        _fixture.WaitForProjections(expectedEventId, testOutputHelper);

    protected Task PauseEventSourcingDbContainer(CancellationToken cancellationToken) =>
        _fixture.PauseEventSourcingDbContainer(cancellationToken);

    protected Task UnpauseEventSourcingDbContainer(CancellationToken cancellationToken) =>
        _fixture.UnpauseEventSourcingDbContainer(cancellationToken);
}
