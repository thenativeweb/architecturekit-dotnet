using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Projecting;

/// <summary>
///   Implementations provide access to projections using a persistence mechanism of choice.
/// </summary>
public interface IProjectionDataStore<TProjection, TId> where TProjection : Projection<TId>
{
    public Task<TProjection?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken
    );

    public Task Create(
        TProjection projection,
        CancellationToken cancellationToken
    );

    public Task Update(
        TProjection projection,
        CancellationToken cancellationToken
    );

    public Task DeleteById(
        TId id,
        CancellationToken cancellationToken
    );
}
