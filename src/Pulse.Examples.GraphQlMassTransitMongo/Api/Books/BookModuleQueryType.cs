using Pulse.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections;
using Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;

namespace Pulse.Examples.GraphQlMassTransitMongo.Api.Books;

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
