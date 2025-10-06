namespace Pulse.Projecting;

public class InMemoryInstanceProjectionRepository<T>
  : IInstanceProjectionRepository<T> where T : IInstanceProjection<T>, new()
{
  private ProjectionChange<T>? _store;

  public Task<ProjectionChange<T>?> Get(
    CancellationToken cancellationToken
  ) => Task.FromResult(_store);

  public Task Upsert(ProjectionChange<T> change, CancellationToken cancellationToken = default)
  {
    _store = change;

    return Task.CompletedTask;
  }
}
