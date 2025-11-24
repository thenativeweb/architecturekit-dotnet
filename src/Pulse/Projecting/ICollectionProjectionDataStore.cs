using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

/// <summary>
///   Implementations provide access to collections of projections
///   making use of a persistence mechanism of choice.
/// </summary>
public interface ICollectionProjectionDataStore<T, TId> where T : ICollectionProjection<T, TId>, new()
{
    public Task<ProjectionChange<T>?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken = default
    );

    public Task Upsert(
        ProjectionChange<T> change,
        CancellationToken cancellationToken = default
    );
}
