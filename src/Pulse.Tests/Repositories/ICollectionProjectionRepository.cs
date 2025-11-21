namespace Pulse.Tests.Repositories;

public interface ICollectionProjectionRepository<T, TId>
{
  Task<T> GetById(
    TId id,
    CancellationToken cancellationToken
  );

  Task<IEnumerable<T>> GetAll(
    CancellationToken cancellationToken
  );
}
