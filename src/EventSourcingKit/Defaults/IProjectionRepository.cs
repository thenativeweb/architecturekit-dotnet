using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Defaults;

public interface IProjectionRepository<T, TId>
{
    public Task<T> GetById(
        TId id,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<T>> GetManyById(
        IEnumerable<TId> ids,
        CancellationToken cancellationToken
    );

    public Task<IEnumerable<T>> GetAll(
        CancellationToken cancellationToken
    );
}
