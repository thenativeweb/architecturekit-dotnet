using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pulse.Observing;
using Pulse.Store;

namespace Pulse;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPulse(
        this IServiceCollection services,
        IConfiguration configuration,
        IEnumerable<Assembly> assemblies,
        Action<PulseOptions>? configureOptions = null
    )
    {
        services
            .AddOptions<PulseOptions>()
            .Bind(configuration.GetSection("Pulse"))
            .ValidateOnStart();

        if (configureOptions is not null)
        {
            services.PostConfigure(configureOptions);
        }

        services.AddSingleton<IEventVerificationOptionsProvider>(sp =>
            {
                var options = sp.GetRequiredService<IOptions<PulseOptions>>().Value;

                return new EventVerificationOptionsProvider(
                    options.EventVerificationPolicy,
                    options.PublicKeyFilePath
                );
            }
        );

        services.AddScoped<IEventStore, EventStore>();
        services.AddSingleton<IEventDiscovery>(sp =>
            {
                var logger = sp.GetRequiredService<ILogger<EventDiscovery>>();

                return new EventDiscovery(logger, [.. assemblies]);
            }
        );
        services.AddScoped<IEventSchemaRegistrar, EventSchemaRegistrar>();
        services.AddScoped<IEventConverter, EventConverter>();
        services.AddScoped<IEventTypeConverter, EventTypeConverter>();

        services.AddSingleton<IEventStoreObserver, EventStoreObserver>();
        services.AddHostedService<InitializationService>();

        services.AddReducers(assemblies);
        services.AddScoped<IReducerProvider, ReducerProvider>();

        return services;
    }

    private static void AddReducers(
        this IServiceCollection services,
        IEnumerable<Assembly> assemblies,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
    {
        var reducerType = typeof(IReducer<,,>);
        var reducers = GetTypesAssignableTo(assemblies, reducerType);

        foreach (var reducer in reducers)
        {
            foreach (var implementation in reducer.ImplementedInterfaces)
            {
                if (!implementation.IsGenericType)
                {
                    continue;
                }

                var serviceType = implementation.ContainsGenericParameters
                    ? reducerType
                    : implementation;

                services.Add(new ServiceDescriptor(serviceType, reducer, lifetime));
            }
        }
    }

    private static IEnumerable<TypeInfo> GetTypesAssignableTo(
        IEnumerable<Assembly> assemblies,
        Type type
    )
    {
        return assemblies
            .SelectMany(a => a.DefinedTypes)
            .Where(t =>
                t is { IsClass: true, IsAbstract: false }
                && t != type
                && t.GetInterfaces()
                    .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == type)
            );
    }
}
