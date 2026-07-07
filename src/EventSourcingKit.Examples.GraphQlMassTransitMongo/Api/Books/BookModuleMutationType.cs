using System;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using HotChocolate.Types;
using MassTransit;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public class BookModuleMutationType : ObjectTypeExtension<Mutation>
{
    protected override void Configure(IObjectTypeDescriptor<Mutation> descriptor)
    {
        descriptor
            .Field("registerBook")
            .Argument("input", a => a.Type<RegisterBookCommandType>())
            .Resolve<Guid>(async context =>
                {
                    var command = context.ArgumentValue<RegisterBookCommand>("input");

                    var client = context.Service<IRequestClient<RegisterBookCommand>>();
                    var response = await client.GetResponse<RegisterBookCommandResult>(command, context.RequestAborted);

                    return response.Message.BookId;
                }
            );

    }
}
