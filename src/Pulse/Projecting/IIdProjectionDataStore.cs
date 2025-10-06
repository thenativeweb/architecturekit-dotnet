namespace Pulse.Projecting;

/// <summary>
///   Implementations provide access to identified projections
///   making use of a persistence mechanism of choice.
/// </summary>
public interface IIdProjectionDataStore<T, TId> where T : IIdProjection<T, TId>, new()
{
  Task<ProjectionChange<T>?> GetByIdIfExisting(
    TId id,
    CancellationToken cancellationToken = default
  );

  Task Upsert(
    ProjectionChange<T> change,
    CancellationToken cancellationToken = default
  );
}
