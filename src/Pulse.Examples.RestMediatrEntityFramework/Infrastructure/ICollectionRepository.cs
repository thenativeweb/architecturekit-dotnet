namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public interface ICollectionRepository<T, TId>
{
  Task<T> GetById(
    TId id,
    CancellationToken cancellationToken
  );

  Task<IEnumerable<T>> GetAll(
    CancellationToken cancellationToken
  );
}
