using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Projecting;
using MongoDB.Driver;
using KeyNotFoundException = System.Collections.Generic.KeyNotFoundException;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;

public class ProjectionRepository<TProjection, TId>(
    IMongoDatabase database,
    CollectionNames collectionNames
) : IProjectionDataStore<TProjection, TId>, IProjectionRepository<TProjection, TId>
    where TProjection : Projection<TId>, new()
{
    private readonly IMongoCollection<TProjection> _collection =
        database.GetCollection<TProjection>(collectionNames.GetNameFor<TProjection>());

    public async Task<IEnumerable<TProjection>> FilterBy(
        Expression<Func<TProjection, bool>> filter,
        CancellationToken cancellationToken
    )
    {
        var documents = await _collection.FindAsync(filter, cancellationToken: cancellationToken);

        return documents.ToEnumerable(cancellationToken: cancellationToken);
    }

    public IEnumerable<TProjected> FilterBy<TProjected>(
        Expression<Func<TProjection, bool>> filter,
        Expression<Func<TProjection, TProjected>> projectionExpression,
        CancellationToken cancellationToken
    )
    {
        return _collection
            .Find(filter)
            .Project(projectionExpression)
            .ToEnumerable(cancellationToken: cancellationToken);
    }

    public async Task<IEnumerable<TProjection>> GetManyById(
        IEnumerable<TId> ids,
        CancellationToken cancellationToken
    )
    {
        var documentIds = ids.ToList();
        var filter = Builders<TProjection>.Filter.In(d => d.Id, documentIds.Select(id => id));
        var documentsCursor = await _collection.FindAsync(filter, cancellationToken: cancellationToken);
        var documents = await documentsCursor.ToListAsync(cancellationToken: cancellationToken);

        return documentIds.Count != documents.Count
            ? throw new KeyNotFoundException("One or more documents have not been found in the database.")
            : documents;
    }

    public async Task<IEnumerable<TProjection>> GetAll(
        CancellationToken cancellationToken
    )
    {
        var documents = await _collection.FindAsync(
            Builders<TProjection>.Filter.Empty,
            cancellationToken: cancellationToken
        );

        return documents.ToEnumerable(cancellationToken: cancellationToken);
    }

    public async Task<TProjection> GetById(
        TId id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var filter = Builders<TProjection>.Filter.Eq(d => d.Id, id);
            var documents = await _collection.FindAsync(filter, cancellationToken: cancellationToken);

            return await documents.SingleAsync(cancellationToken: cancellationToken);
        }
        catch (InvalidOperationException)
        {
            throw new KeyNotFoundException(
                $"Document {typeof(TProjection).Name} with id {id} was not found in the database"
            );
        }
    }

    public async Task<TProjection?> GetByIdIfExisting(
        TId id,
        CancellationToken cancellationToken
    )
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

    public async Task Create(
        TProjection document,
        CancellationToken cancellationToken
    )
    {
        await _collection.InsertOneAsync(
            document,
            cancellationToken: cancellationToken
        );
    }

    public async Task Update(
        TProjection document,
        CancellationToken cancellationToken
    )
    {
        var options = new FindOneAndReplaceOptions<TProjection> { IsUpsert = true };
        var filter = Builders<TProjection>.Filter.Eq<TId>(d => d.Id, document.Id);
        await _collection.FindOneAndReplaceAsync(
            filter,
            document,
            options,
            cancellationToken: cancellationToken
        );
    }

    public async Task DeleteById(
        TId id,
        CancellationToken cancellationToken
    )
    {
        var filter = Builders<TProjection>.Filter.Eq(d => d.Id, id);
        await _collection.DeleteOneAsync(filter, cancellationToken: cancellationToken);
    }
}
