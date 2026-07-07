using System.Reflection;
using EventSourcingKit.Examples.RestMediatrPostgres.Shared;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain;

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
