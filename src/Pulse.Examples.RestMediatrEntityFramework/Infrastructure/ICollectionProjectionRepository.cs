namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public interface ICollectionProjectionRepository<T, TId>
{
    public Task<T> GetById(
        TId id,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<T>> GetAll(
        CancellationToken cancellationToken
    );
}

