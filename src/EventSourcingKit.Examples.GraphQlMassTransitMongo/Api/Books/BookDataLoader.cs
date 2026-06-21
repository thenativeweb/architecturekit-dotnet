using EventSourcingKit.Defaults;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public class BookDataLoader(
    IProjectionRepository<Book, Guid> repository,
    IBatchScheduler batchScheduler,
    DataLoaderOptions options
) : BatchDataLoader<Guid, Book>(batchScheduler, options)
{
    protected override async Task<IReadOnlyDictionary<Guid, Book>> LoadBatchAsync(
        IReadOnlyList<Guid> keys,
        CancellationToken cancellationToken
    ) => (await repository.GetManyById(keys, cancellationToken)).ToDictionary(r => r.Id);
}
