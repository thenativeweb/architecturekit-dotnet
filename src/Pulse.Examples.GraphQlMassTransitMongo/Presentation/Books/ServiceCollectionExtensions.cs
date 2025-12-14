namespace Pulse.Examples.GraphQlMassTransitMongo.Presentation.Books;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBookModule(this IServiceCollection services)
    {
        return services
            .AddDataLoader<BookDataLoader>();
    }
}
