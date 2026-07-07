using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using EventSourcingKit.Observing;
using EventSourcingKit.Store;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EventSourcingKit;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEventSourcingKit(
        this IServiceCollection services,
        IConfiguration configuration,
        IReadOnlyCollection<Assembly> assemblies,
        Action<EventSourcingKitOptions>? configureOptions = null
    )
    {
        services.AddSingleton<IValidateOptions<EventSourcingKitOptions>, EventSourcingKitOptionsValidator>();
        services
            .AddOptions<EventSourcingKitOptions>()
            .Bind(configuration.GetSection("EventSourcingKit"))
            .ValidateOnStart();

        if (configureOptions is not null)
        {
            services.PostConfigure(configureOptions);
        }

        services.AddSingleton<IEventVerificationOptionsProvider>(sp =>
            {
                var options = sp.GetRequiredService<IOptions<EventSourcingKitOptions>>().Value;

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

                return new EventDiscovery(logger, assemblies);
            }
        );
        services.AddScoped<IEventSchemaRegistrar, EventSchemaRegistrar>();
        services.AddScoped<IEventConverter, EventConverter>();
        services.AddScoped<IEventTypeConverter, EventTypeConverter>();

        services.AddSingleton<IEventStoreObserver, EventStoreObserver>(sp =>
            {
                var logger = sp.GetRequiredService<ILogger<EventStoreObserver>>();
                var options = sp.GetRequiredService<IOptions<EventSourcingKitOptions>>().Value;

                return new EventStoreObserver(
                    logger,
                    sp,
                    options.ObservationRetryPolicy
                );
            }
        );
        services.AddHostedService<InitializationService>();

        services.AddReducers(assemblies, typeof(Projecting.IReducer<,,>));
        services.AddReducers(assemblies, typeof(Replaying.IReducer<,,>));
        services.AddReducers(assemblies, typeof(Replaying.IReducer<,>));

        services.AddScoped<IReducerProvider, ReducerProvider>();

        services.AddDefaultCheckpointStore();

        return services;
    }

    private static void AddReducers(
        this IServiceCollection services,
        IEnumerable<Assembly> assemblies,
        Type type,
        ServiceLifetime lifetime = ServiceLifetime.Scoped
    )
    {
        var reducers = GetTypesAssignableTo(assemblies, type);

        foreach (var reducer in reducers)
        {
            foreach (var implementation in reducer.ImplementedInterfaces)
            {
                if (!implementation.IsGenericType)
                {
                    continue;
                }

                var serviceType = implementation.ContainsGenericParameters
                    ? type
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
