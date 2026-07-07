using Microsoft.Extensions.DependencyInjection;
namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Api.Books;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddBookModule(this IServiceCollection services)
    {
        return services
            .AddDataLoader<BookDataLoader>();
    }
}
