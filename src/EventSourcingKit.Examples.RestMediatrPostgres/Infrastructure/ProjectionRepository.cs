using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Projecting;
using Microsoft.EntityFrameworkCore;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public class ProjectionRepository<TProjection, TId>(
    PostgreSqlDbContext dbContext
) : IProjectionDataStore<TProjection, TId>, IProjectionRepository<TProjection, TId>
    where TProjection : Projection<TId>, new()
{
    public async Task<TProjection> GetById(
        TId id,
        CancellationToken cancellationToken
    )
    {
        var projectionChange = await dbContext.Set<TProjection>()
            .AsNoTracking()
            .SingleAsync(b => b.Id!.Equals(id), cancellationToken);

        return projectionChange;
    }

    public async Task<IEnumerable<TProjection>> GetAll(
        CancellationToken cancellationToken
    )
    {
        return await dbContext.Set<TProjection>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<TProjection?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken
    )
    {
        return await dbContext.Set<TProjection>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id!.Equals(id), cancellationToken);
    }

    public async Task Create(
        TProjection projection,
        CancellationToken cancellationToken
    )
    {
        dbContext.Set<TProjection>().Add(projection);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Update(
        TProjection projection,
        CancellationToken cancellationToken
    )
    {
        dbContext.Set<TProjection>().Update(projection);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteById(
        TId id,
        CancellationToken cancellationToken
    )
    {
        var projectionChange = await dbContext.Set<TProjection>()
            .AsNoTracking()
            .SingleAsync(b => b.Id!.Equals(id), cancellationToken);

        dbContext.Set<TProjection>().Remove(projectionChange);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
