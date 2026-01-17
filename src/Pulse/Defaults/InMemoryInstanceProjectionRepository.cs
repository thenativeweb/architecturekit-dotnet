using Pulse.Annotations;
using Pulse.Projecting;

namespace Pulse.Defaults;

public class InMemoryInstanceProjectionRepository<T>
    : IInstanceProjectionDataStore<T> where T : InstanceProjection<T>, new()
{
    private T? _store;

    public Task<T?> GetIfExisting(
        CancellationToken cancellationToken = default
    ) => Task.FromResult(_store);

    public Task Upsert(T projection, CancellationToken cancellationToken = default)
    {
        _store = projection;

        return Task.CompletedTask;
    }
}

