namespace Pulse.Examples.RestMediatrPostgres.Presentation;

public static class ServiceCollectionExtensions
{
    public static void AddPresentation(
        this IServiceCollection services
    )
    {
        services.AddControllers();
    }
}
