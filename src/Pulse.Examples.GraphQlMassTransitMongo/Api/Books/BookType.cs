using Pulse.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;

namespace Pulse.Examples.GraphQlMassTransitMongo.Api.Books;

public class BookType : ObjectType<Book>
{
    protected override void Configure(IObjectTypeDescriptor<Book> descriptor)
    {
        descriptor.BindFieldsExplicitly();

        descriptor
            .ImplementsNode()
            .IdField(r => r.Id)
            .ResolveNode((context, id) =>
                context.Service<BookDataLoader>().LoadAsync(id, context.RequestAborted)
            );

        descriptor.Field(b => b.Author);
        descriptor.Field(b => b.Title);
    }
}
