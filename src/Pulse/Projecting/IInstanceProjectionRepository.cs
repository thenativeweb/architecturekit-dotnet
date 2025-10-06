namespace Pulse.Projecting;

public interface IInstanceProjectionRepository<T> where T : IInstanceProjection<T>, new()
{
  Task<ProjectionChange<T>?> Get(
    CancellationToken cancellationToken = default
  );

  Task Upsert(
    ProjectionChange<T> change,
    CancellationToken cancellationToken = default
  );
}
