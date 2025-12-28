using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

public class RegisterBookCommandType : InputObjectType<RegisterBookCommand>
{
    protected override void Configure(IInputObjectTypeDescriptor<RegisterBookCommand> descriptor)
    {
        descriptor.Field(f => f.Title);

        descriptor.Field(f => f.Author);
    }
}
