namespace Pulse.Defaults;

public interface ICollectionProjectionRepository<T, TId>
{
    public Task<T> GetById(
        TId id,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<T>> GetManyById(
        IEnumerable<TId> ids,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<T>> GetAll(
        CancellationToken cancellationToken
    );
}
