using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;
using HotChocolate.Types;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public class RegisterBookCommandType : InputObjectType<RegisterBookCommand>
{
    protected override void Configure(IInputObjectTypeDescriptor<RegisterBookCommand> descriptor)
    {
        descriptor.Field(f => f.Title);

        descriptor.Field(f => f.Author);
    }
}
