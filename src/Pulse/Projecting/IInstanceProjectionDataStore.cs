using Pulse.Annotations;

namespace Pulse.Projecting;

/// <summary>
///   Implementations provide access to instance projections
///   making use of a persistence mechanism of choice.
/// </summary>
public interface IInstanceProjectionDataStore<T> where T : InstanceProjection<T>, new()
{
    public Task<T?> GetIfExisting(
        CancellationToken cancellationToken
    );

    public Task Upsert(
        T projection,
        CancellationToken cancellationToken
    );
}

