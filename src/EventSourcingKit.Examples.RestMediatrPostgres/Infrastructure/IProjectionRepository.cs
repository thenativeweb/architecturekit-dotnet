using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;

public interface IProjectionRepository<TProjection, TId>
{
    public Task<TProjection> GetById(
        TId id,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<TProjection>> GetAll(
        CancellationToken cancellationToken
    );
}

