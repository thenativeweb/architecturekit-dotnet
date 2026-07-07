using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Projecting;

namespace EventSourcingKit.Defaults;

public class InMemoryProjectionRepository<TProjection, TId>
    : IProjectionDataStore<TProjection, TId>, IProjectionRepository<TProjection, TId>
    where TProjection : Projection<TId> where TId : notnull
{
    private readonly ConcurrentDictionary<TId, TProjection> _store = new();

    public Task<IEnumerable<TProjection>> GetAll(CancellationToken _)
    {
        return Task.FromResult(_store.Values.AsEnumerable());
    }

    public Task<TProjection?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken
    )
    {
        var change = _store.GetValueOrDefault(id);

        return Task.FromResult(change);
    }

    public Task<TProjection> GetById(
        TId id,
        CancellationToken _
    )
    {
        return _store.TryGetValue(id, out var value)
            ? Task.FromResult(value)
            : throw new KeyNotFoundException($"Projection {typeof(TProjection).Name} with id {id} not found.");
    }

    public Task<IEnumerable<TProjection>> Filter(
        Expression<Func<TProjection, bool>> filter,
        CancellationToken _
    )
    {
        var compiled = filter.Compile();
        var result = _store.Values.Where(pc => compiled(pc));

        return Task.FromResult(result.AsEnumerable());
    }

    public Task<IEnumerable<TProjection>> GetManyById(
        IEnumerable<TId> ids,
        CancellationToken _
    )
    {
        var result = ids
            .Select(id => _store.GetValueOrDefault(id))
            .OfType<TProjection>();

        return Task.FromResult(result.AsEnumerable());
    }

    public Task Create(
        TProjection projection,
        CancellationToken cancellationToken
    )
    {
        _store[projection.Id] = projection;

        return Task.CompletedTask;
    }

    public Task Update(
        TProjection projection,
        CancellationToken cancellationToken
    )
    {
        _store[projection.Id] = projection;

        return Task.CompletedTask;
    }

    public Task DeleteById(TId id, CancellationToken cancellationToken)
    {
        _store.TryRemove(id, out _);

        return Task.CompletedTask;
    }
}
