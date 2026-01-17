using System.Collections.Concurrent;
using System.Linq.Expressions;
using Pulse.Annotations;
using Pulse.Projecting;

namespace Pulse.Defaults;

public class InMemoryCollectionProjectionProjectionRepository<T, TId>
    : ICollectionProjectionDataStore<T, TId>, ICollectionProjectionRepository<T, TId>
    where T : CollectionProjection<T, TId>, new() where TId : notnull
{
    private readonly ConcurrentDictionary<TId, T> _store = new();

    public Task<IEnumerable<T>> GetAll(CancellationToken _ = default)
    {
        return Task.FromResult(_store.Values.AsEnumerable());
    }

    public Task<T?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken = default
    )
    {
        var change = _store.GetValueOrDefault(id);

        return Task.FromResult(change);
    }

    public Task<T> GetById(
        TId id,
        CancellationToken _ = default
    )
    {
        return _store.TryGetValue(id, out var value)
            ? Task.FromResult(value)
            : throw new KeyNotFoundException($"Projection {typeof(T).Name} with id {id} not found.");
    }

    public Task<IEnumerable<T>> Filter(
        Expression<Func<T, bool>> filter,
        CancellationToken _ = default
    )
    {
        var compiled = filter.Compile();
        var result = _store.Values.Where(pc => compiled(pc));

        return Task.FromResult(result.AsEnumerable());
    }

    public Task<IEnumerable<T>> GetManyById(
        IEnumerable<TId> ids,
        CancellationToken _ = default
    )
    {
        var result = ids
            .Select(id => _store.GetValueOrDefault(id))
            .OfType<T>();

        return Task.FromResult(result.AsEnumerable());
    }

    public Task Upsert(
        T projection,
        CancellationToken cancellationToken = default
    )
    {
        _store[projection.Id] = projection;

        return Task.CompletedTask;
    }
}

