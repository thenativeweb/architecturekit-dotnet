using Microsoft.EntityFrameworkCore;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

public class CollectionRepository<T, TId>(
  ExampleDbContext dbContext
) : ICollectionProjectionDataStore<T, TId>, ICollectionRepository<T, TId> where T : CollectionProjection<T, TId>, new()
{
  public async Task<T> GetById(
    TId id,
    CancellationToken cancellationToken
  )
  {
    var projectionChange = await dbContext.Set<T>()
      .AsNoTracking()
      .SingleAsync(b => b.Id!.Equals(id), cancellationToken);

    return projectionChange;
  }

  public async Task<IEnumerable<T>> GetAll(
    CancellationToken cancellationToken
  )
  {
    return await dbContext.Set<T>()
      .AsNoTracking()
      .ToListAsync(cancellationToken);
  }

  public async Task<T?> GetByIdIfExisting(
    TId id,
    CancellationToken cancellationToken
  )
  {
    return await dbContext.Set<T>()
      .AsNoTracking()
      .SingleOrDefaultAsync(b => b.Id!.Equals(id), cancellationToken);
  }

  public async Task Upsert(
    T projection,
    CancellationToken cancellationToken
  )
  {
    dbContext.Set<T>().Update(projection);

    await dbContext.SaveChangesAsync(cancellationToken);
  }
}
