using HotChocolate.Execution.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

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
