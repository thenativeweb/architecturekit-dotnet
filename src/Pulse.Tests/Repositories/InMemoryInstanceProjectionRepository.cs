using System.Threading;
using System.Threading.Tasks;
using Pulse.Projecting;

namespace Pulse.Tests.Repositories;

public class InMemoryInstanceProjectionRepository<T>
    : IInstanceProjectionDataStore<T> where T : IInstanceProjection<T>, new()
{
    private ProjectionChange<T>? _store;

    public Task<ProjectionChange<T>?> GetIfExisting(
        CancellationToken cancellationToken = default
    ) => Task.FromResult(_store);

    public Task Upsert(ProjectionChange<T> change, CancellationToken cancellationToken = default)
    {
        _store = change;

        return Task.CompletedTask;
    }
}
