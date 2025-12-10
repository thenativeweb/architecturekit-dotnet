using System.Reflection;
using MediatR;
using Pulse.Examples.RestMediatrPostgres.Shared;

namespace Pulse.Examples.RestMediatrPostgres.Application;

public static class ServiceCollectionExtensions
{
    public static void AddApplication(
        this IServiceCollection services,
        Assembly assembly
    )
    {
        services.AddMediatR(c => c.RegisterServicesFromAssembly(assembly));
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
    }
}
