using Pulse.Defaults;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

public class BookModuleQueryType : ObjectTypeExtension<Query>
{
    protected override void Configure(IObjectTypeDescriptor<Query> descriptor)
    {
        descriptor
            .Field("getBooks")
            .Resolve<IEnumerable<Book>>(async context =>
                await context.Service<ICollectionProjectionRepository<Book, Guid>>().GetAll(
                    context.RequestAborted
                )
            );
    }
}
