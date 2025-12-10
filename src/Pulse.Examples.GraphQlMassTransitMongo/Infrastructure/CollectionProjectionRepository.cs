using System.Linq.Expressions;
using MongoDB.Driver;
using Pulse.Defaults;
using Pulse.Projecting;

namespace Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;

public class CollectionProjectionRepository<T, TId>(
    IMongoDatabase database,
    CollectionNames collectionNames
) : ICollectionProjectionDataStore<T, TId>, ICollectionProjectionRepository<T, TId>
    where T : CollectionProjection<T, TId>, new()
{
    private readonly IMongoCollection<T> _collection = database.GetCollection<T>(collectionNames.GetNameFor<T>());

    public async Task<IEnumerable<T>> FilterBy(
        Expression<Func<T, bool>> filter,
        CancellationToken cancellationToken
    )
    {
        var documents = await _collection.FindAsync(filter, cancellationToken: cancellationToken);

        return documents.ToEnumerable(cancellationToken: cancellationToken);
    }

    public IEnumerable<TProjected> FilterBy<TProjected>(
        Expression<Func<T, bool>> filter,
        Expression<Func<T, TProjected>> projectionExpression,
        CancellationToken cancellationToken
    )
    {
        return _collection
            .Find(filter)
            .Project(projectionExpression)
            .ToEnumerable(cancellationToken: cancellationToken);
    }

    public async Task<IEnumerable<T>> GetAll(CancellationToken cancellationToken)
    {
        var documents = await _collection.FindAsync(
            Builders<T>.Filter.Empty,
            cancellationToken: cancellationToken
        );

        return documents.ToEnumerable(cancellationToken: cancellationToken);
    }

    public async Task<T> GetById(TId id, CancellationToken cancellationToken)
    {
        try
        {
            var filter = Builders<T>.Filter.Eq(d => d.Id, id);
            var documents = await _collection.FindAsync(filter, cancellationToken: cancellationToken);

            return await documents.SingleAsync(cancellationToken: cancellationToken);
        }
        catch (InvalidOperationException)
        {
            throw new KeyNotFoundException(
                $"Document {typeof(T).Name} with id {id} was not found in the database"
            );
        }
    }

    public async Task<T?> GetByIdIfExisting(TId id, CancellationToken cancellationToken)
    {
        try
        {
            return await GetById(id, cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    public async Task Upsert(T document, CancellationToken cancellationToken)
    {
        var options = new FindOneAndReplaceOptions<T> { IsUpsert = true };
        var filter = Builders<T>.Filter.Eq(d => d.Id, document.Id);
        await _collection.FindOneAndReplaceAsync(
            filter,
            document,
            options,
            cancellationToken: cancellationToken
        );
    }
}
