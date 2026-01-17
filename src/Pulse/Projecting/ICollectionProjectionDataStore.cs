using Pulse.Annotations;

namespace Pulse.Projecting;

/// <summary>
///   Implementations provide access to collections of projections
///   making use of a persistence mechanism of choice.
/// </summary>
public interface ICollectionProjectionDataStore<T, TId> where T : CollectionProjection<T, TId>, new()
{
    public Task<T?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken = default
    );

    public Task Upsert(
        T projection,
        CancellationToken cancellationToken = default
    );
}

