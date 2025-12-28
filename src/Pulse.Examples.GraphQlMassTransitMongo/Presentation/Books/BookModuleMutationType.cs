using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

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
