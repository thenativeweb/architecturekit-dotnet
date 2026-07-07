using Microsoft.Extensions.DependencyInjection;
namespace EventSourcingKit.Examples.RestMediatrPostgres.Api;

public static class ServiceCollectionExtensions
{
    public static void AddPresentation(
        this IServiceCollection services
    )
    {
        services.AddControllers();
    }
}
