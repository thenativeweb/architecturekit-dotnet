using Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation;

public static class ServiceCollectionExtensions
{
    public static void AddPresentation(
        this IServiceCollection services,
        IHostEnvironment environment
    )
    {
        services.AddGraphQL();

        services
            .AddGraphQLServer()
            .AddGlobalObjectIdentification()
            .AddQueryType<Query>()
            .AddMutationType<Mutation>()
            .AddBookModule()
            .ModifyRequestOptions(o => o.IncludeExceptionDetails = environment.IsDevelopment());

        services
            .AddBookModule();
    }
}
