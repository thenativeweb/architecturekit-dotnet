using System;
using EventSourcingDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArchitectureKit.DependencyInjection;

/// <summary>
/// Registers ArchitectureKit with the container of an application.
/// </summary>
public static class ServiceCollectionExtensions
{
    private const string SectionName = "ArchitectureKit";

    /// <summary>
    /// Registers a <see cref="Store"/> as a singleton, with options bound from the section
    /// <c>ArchitectureKit</c> of the configuration, and checked when the application starts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The store reads and writes with the <see cref="IClient"/> of the container, which
    /// <c>AddEventSourcingDb</c> of the client of EventSourcingDB registers. It gets a client from
    /// the container for every request, rather than holding on to one, since those clients are
    /// typed HttpClients, whose handlers have to be renewed, for example to follow a change of DNS.
    /// </para>
    /// <para>
    /// The store is a singleton, so that its state cache serves every request. The options are
    /// checked as the constructor of the store checks them, and a missing source fails as well, all
    /// of it when the application starts rather than on the first request.
    /// </para>
    /// </remarks>
    /// <param name="services">The services to add the store to.</param>
    /// <param name="configuration">The configuration to bind the options from.</param>
    /// <param name="configureOptions">A function that changes the options after they are bound, or <see langword="null"/>.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
    public static IServiceCollection AddArchitectureKit(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<ArchitectureKitOptions>? configureOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<ArchitectureKitOptions>()
            .Bind(configuration.GetSection(SectionName))
            .ValidateOnStart();

        if (configureOptions is not null)
        {
            services.PostConfigure(configureOptions);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ArchitectureKitOptions>, ArchitectureKitOptionsValidator>());

        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<ArchitectureKitOptions>>().Value;

            // The store gets its clients from the root of the container, since it is a singleton.
            // That keeps no client alive, since a client is not disposable, so the container does
            // not hold on to it to dispose of it later. If it were, every request would leave one.
            return new Store(serviceProvider.GetRequiredService<IClient>, options.Source, options, serviceProvider.GetService<ILogger<Store>>());
        });

        return services;
    }

    // Checks the options as the constructor of the store checks them, with the same messages, and
    // checks that they have a source, which the configuration may lack, although the property is
    // required, since binding does not know about that.
    private sealed class ArchitectureKitOptionsValidator : IValidateOptions<ArchitectureKitOptions>
    {
        public ValidateOptionsResult Validate(string? name, ArchitectureKitOptions options)
        {
            if (string.IsNullOrEmpty(options.Source))
            {
                return ValidateOptionsResult.Fail($"The option {nameof(ArchitectureKitOptions.Source)} needs the source of the events the store writes.");
            }

            return Store.ProblemWith(options) is { } problem
                ? ValidateOptionsResult.Fail(problem)
                : ValidateOptionsResult.Success;
        }
    }
}
