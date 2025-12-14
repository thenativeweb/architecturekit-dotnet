using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

public class BookDataLoader(
    ICollectionProjectionRepository<Book, Guid> repository,
    IBatchScheduler batchScheduler,
    DataLoaderOptions options
) : BatchDataLoader<Guid, Book>(batchScheduler, options)
{
    protected override async Task<IReadOnlyDictionary<Guid, Book>> LoadBatchAsync(
        IReadOnlyList<Guid> keys,
        CancellationToken cancellationToken
    ) => (await repository.GetManyById(keys, cancellationToken)).ToDictionary(r => r.Id);
}
