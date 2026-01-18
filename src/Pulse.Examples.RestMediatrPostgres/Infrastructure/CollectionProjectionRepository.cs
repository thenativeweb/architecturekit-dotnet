using Microsoft.EntityFrameworkCore;
using Pulse.Annotations;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrPostgres.Infrastructure;

public class CollectionProjectionRepository<T, TId>(
    PostgreSqlDbContext dbContext
) : ICollectionProjectionDataStore<T, TId>, ICollectionProjectionRepository<T, TId>
    where T : CollectionProjection<T, TId>, new()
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
            .SingleOrDefaultAsync(b => b.Id!.Equals(id), cancellationToken);
    }

    public async Task Upsert(
        T projection,
        CancellationToken cancellationToken
    )
    {
        var existing = await GetByIdIfExisting(projection.Id, cancellationToken);
        if (existing is null)
        {
            dbContext.Set<T>().Add(projection);
        }
        else
        {
            dbContext.Set<T>().Update(projection);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

