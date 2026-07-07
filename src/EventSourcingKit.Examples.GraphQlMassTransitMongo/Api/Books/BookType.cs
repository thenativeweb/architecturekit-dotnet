using System;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using HotChocolate.Types;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public class BookType : ObjectType<Book>
{
    protected override void Configure(IObjectTypeDescriptor<Book> descriptor)
    {
        descriptor.BindFieldsExplicitly();

        descriptor
            .ImplementsNode().IdField<Guid>(r => r.Id)
            .ResolveNode((context, id) =>
                context.Service<BookDataLoader>().LoadAsync(id, context.RequestAborted)
            );

        descriptor.Field(b => b.Author);
        descriptor.Field(b => b.Title);
    }
}
