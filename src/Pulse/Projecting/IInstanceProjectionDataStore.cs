using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.Projecting;

/// <summary>
///   Implementations provide access to instance projections
///   making use of a persistence mechanism of choice.
/// </summary>
public interface IInstanceProjectionDataStore<T> where T : IInstanceProjection<T>, new()
{
    public Task<ProjectionChange<T>?> GetIfExisting(
        CancellationToken cancellationToken = default
    );

    public Task Upsert(
        ProjectionChange<T> change,
        CancellationToken cancellationToken = default
    );
}
