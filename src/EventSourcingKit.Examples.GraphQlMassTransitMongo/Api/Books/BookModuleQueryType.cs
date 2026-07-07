using System;
using System.Collections.Generic;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;
using HotChocolate.Types;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public class BookModuleQueryType : ObjectTypeExtension<Query>
{
    protected override void Configure(IObjectTypeDescriptor<Query> descriptor)
    {
        descriptor
            .Field("getBooks")
            .Resolve<IEnumerable<Book>>(async context =>
                await context.Service<IProjectionRepository<Book, Guid>>().GetAll(
                    context.RequestAborted
                )
            );
    }
}
