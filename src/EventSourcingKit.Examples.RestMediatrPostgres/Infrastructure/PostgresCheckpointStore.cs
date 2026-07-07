using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Observing;
using Microsoft.EntityFrameworkCore;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public class PostgresCheckpointStore(
    PostgreSqlDbContext dbContext
) : ICheckpointStore
{
    public async Task StoreCheckpoint(
        Checkpoint checkpoint,
        CancellationToken cancellationToken
    )
    {
        dbContext.Checkpoints.Add(checkpoint);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<Checkpoint> GetLastCheckpoint(
        CancellationToken cancellationToken
    )
    {
        return await dbContext.Checkpoints
            .OrderByDescending(c => c.EventId)
            .FirstOrDefaultAsync(cancellationToken) ?? new Checkpoint();
    }
}
