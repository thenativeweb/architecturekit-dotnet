using Microsoft.EntityFrameworkCore;
using Pulse.Projecting;

namespace Pulse.Examples.RestMediatrPostgres.Infrastructure;

public class ProjectionRepository<T, TId>(
    PostgreSqlDbContext dbContext
) : IProjectionDataStore<T, TId>, IProjectionRepository<T, TId>
    where T : Projection<TId>, new()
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

    public async Task<T> GetByIdExisting(
        TId id,
        CancellationToken cancellationToken
    )
    {
        return await dbContext.Set<T>()
            .SingleAsync(b => b.Id!.Equals(id), cancellationToken);
    }

    public async Task Update(
        T projection,
        CancellationToken cancellationToken
    )
    {
        dbContext.Set<T>().Update(projection);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteById(
        TId id,
        CancellationToken cancellationToken
    )
    {
        var projectionChange = await dbContext.Set<T>()
            .AsNoTracking()
            .SingleAsync(b => b.Id!.Equals(id), cancellationToken);

        dbContext.Set<T>().Remove(projectionChange);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
