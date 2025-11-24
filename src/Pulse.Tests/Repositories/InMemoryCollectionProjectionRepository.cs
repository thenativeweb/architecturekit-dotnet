using System.Collections.Concurrent;
using System.Linq.Expressions;
using Pulse.Projecting;

namespace Pulse.Tests.Repositories;

public class InMemoryCollectionProjectionRepository<T, TId>
        : ICollectionProjectionDataStore<T, TId> where T : ICollectionProjection<T, TId>, new() where TId : notnull
{
        private readonly ConcurrentDictionary<TId, ProjectionChange<T>> _store = new();

        public Task<IEnumerable<ProjectionChange<T>>> GetAll(CancellationToken _ = default)
        {
            return Task.FromResult(_store.Values.AsEnumerable());
        }

        public Task<ProjectionChange<T>?> GetByIdIfExisting(
            TId id,
            CancellationToken cancellationToken = default
        )
        {
            var change = _store.GetValueOrDefault(id);

            return Task.FromResult(change);
        }

        public Task<ProjectionChange<T>> GetById(
            TId id,
            CancellationToken _ = default
        )
        {
            if (_store.TryGetValue(id, out var value))
            {
                return Task.FromResult(value);
            }

            throw new KeyNotFoundException($"Projection {typeof(T).Name} with id {id} not found.");
        }

        public Task<IEnumerable<ProjectionChange<T>>> Filter(
            Expression<Func<T, bool>> filter,
            CancellationToken _ = default
        )
        {
            var compiled = filter.Compile();
            var result = _store.Values.Where(pc => compiled(pc.State));

            return Task.FromResult(result.AsEnumerable());
        }

        public Task<IEnumerable<ProjectionChange<T>>> GetManyById(
            IEnumerable<TId> ids,
            CancellationToken _ = default
        )
        {
            var result = ids
                .Select(id => _store.GetValueOrDefault(id))
                .OfType<ProjectionChange<T>>();

            return Task.FromResult(result.AsEnumerable());
        }

        public Task Upsert(
            ProjectionChange<T> change,
            CancellationToken cancellationToken = default
        )
        {
            _store[change.State.Id] = change;

            return Task.CompletedTask;
        }
}
