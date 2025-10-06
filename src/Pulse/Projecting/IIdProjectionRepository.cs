using System.Linq.Expressions;

namespace Pulse.Projecting;

public interface IIdProjectionRepository<T, TId> where T : IIdProjection<T, TId>, new()
{
  Task<IEnumerable<ProjectionChange<T>>> GetAll(
    CancellationToken cancellationToken = default
  );

  Task<ProjectionChange<T>?> MaybeGetById(
    TId id,
    CancellationToken cancellationToken = default
  );

  Task<ProjectionChange<T>> GetById(
    TId id,
    CancellationToken cancellationToken = default
  );

  Task<IEnumerable<ProjectionChange<T>>> Filter(
    Expression<Func<T, bool>> filter,
    CancellationToken cancellationToken = default
  );

  Task<IEnumerable<ProjectionChange<T>>> GetManyById(
    IEnumerable<TId> ids,
    CancellationToken cancellationToken = default
  );

  Task Upsert(
    ProjectionChange<T> change,
    CancellationToken cancellationToken = default
  );
}
