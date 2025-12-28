using HotChocolate.Execution.Configuration;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

public static class RequestExecutorBuilderExtensions
{
    public static IRequestExecutorBuilder AddBookModule(
        this IRequestExecutorBuilder builder
    )
    {
        return builder
            .AddTypeExtension<BookModuleQueryType>()
            .AddTypeExtension<BookModuleMutationType>()
            .AddType<BookType>()
            .AddType<RegisterBookCommandType>();
    }
}
