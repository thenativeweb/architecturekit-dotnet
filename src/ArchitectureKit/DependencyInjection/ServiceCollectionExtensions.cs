using System;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using EventSourcingDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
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
    /// <exception cref="NotSupportedException">The application runs with Native AOT, or with reflection turned off for System.Text.Json, as a trimmed application does, which the kit does not support.</exception>
    public static IServiceCollection AddArchitectureKit(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<ArchitectureKitOptions>? configureOptions = null) =>
        services.AddArchitectureKit(configuration, configureOptions, RuntimeFeature.IsDynamicCodeSupported, JsonSerializer.IsReflectionEnabledByDefault);

    // Refuses Native AOT and trimming while the services are registered, so that the application
    // fails as it starts, rather than once the store is first resolved, which an application that
    // only handles commands does with its first request.
    internal static IServiceCollection AddArchitectureKit(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<ArchitectureKitOptions>? configureOptions,
        bool isDynamicCodeSupported,
        bool isReflectionEnabledByDefault)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        UnsupportedRuntime.ThrowIfUnsupported(isDynamicCodeSupported, isReflectionEnabledByDefault);

        services
            .AddOptions<ArchitectureKitOptions>()
            .Bind(configuration.GetSection(SectionName))
            .ValidateOnStart();

        if (configureOptions is not null)
        {
            services.PostConfigure(configureOptions);
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ArchitectureKitOptions>, ArchitectureKitOptionsValidator>());

        // The runs are there even without any projection, so that an application that asks for
        // them, such as one that registers its projections only under some condition, finds none
        // rather than failing. They are the same ones the projections are started into, since both
        // registrations add them only if they are missing.
        services.TryAddSingleton(_ => new ProjectionRuns());

        services.AddSingleton(serviceProvider =>
        {
            var options = serviceProvider.GetRequiredService<IOptions<ArchitectureKitOptions>>().Value;

            // The store gets its clients from the root of the container, since it is a singleton.
            // That keeps no client alive, since a client is not disposable, so the container does
            // not hold on to it to dispose of it later. If it were, every request would leave one.
            return new Store(serviceProvider.GetRequiredService<IClient>, options.Source, options, serviceProvider.GetService<ILogger<Store>>(), isDynamicCodeSupported, isReflectionEnabledByDefault);
        });

        return services;
    }

    /// <summary>
    /// Registers a projection that runs as long as the application does: it starts once the
    /// application starts, as <see cref="Store.StartProjection"/> starts it, and stops once the
    /// application stops. The projection is the one the container holds, or, if it holds none, one
    /// that is created with the services its constructor needs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The application does not wait for the projection to catch up while it starts. To wait for
    /// that, start the application, and only then hand the <see cref="ProjectionRuns"/> of the
    /// container to <see cref="ProjectionRun.WaitCaughtUpAsync"/>, since they are empty before, and
    /// it completes at once without any run. While the application stops, it waits until the run
    /// has ended, or until it should no longer stop gracefully.
    /// </para>
    /// <para>
    /// The projection is created once the application starts, from the root of the container,
    /// since it runs as long as the application does. It needs a scope of its own to use services
    /// that live for a scope only. A projection that is transactional as well fails the start of
    /// the application, since it has to be registered with
    /// <see cref="AddTransactionalProjection{TProjection}"/>. If the container
    /// holds none, the projection that is created for it is disposed of once its run has ended, if
    /// it is disposable, while one that the container holds is disposed of by the container.
    /// </para>
    /// <para>
    /// If the run fails for good, the application stops, as it does when a <c>BackgroundService</c>
    /// fails. On .NET 11, <c>RunAsync</c>, <c>StopAsync</c>, and <c>WaitForShutdownAsync</c> of the
    /// host then throw the failure of the run, or an <see cref="AggregateException"/> with the
    /// failures of several runs, as they do for a <c>BackgroundService</c>.
    /// </para>
    /// </remarks>
    /// <typeparam name="TProjection">The type of the projection.</typeparam>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="subjects"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddProjection<TProjection>(this IServiceCollection services, Subjects subjects, ProjectionOptions? options = null)
        where TProjection : class, IProjection
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
        {
            RefuseTransactional(typeof(TProjection));

            return StartHeldOrCreated<TProjection>(serviceProvider, projection =>
            {
                RefuseTransactional(projection);

                return store.StartProjection(subjects, projection, options, cancellationToken);
            });
        });
    }

    /// <summary>
    /// Registers a projection that runs as long as the application does, as
    /// <see cref="AddProjection{TProjection}"/> does, but creates it with the given function.
    /// </summary>
    /// <remarks>
    /// The function is called once the application starts, with the root of the container. The
    /// projection it returns is not disposed of, since it may be one that the container holds,
    /// which disposes of it itself.
    /// </remarks>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="create">The function that creates the projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/>, <paramref name="subjects"/>, or <paramref name="create"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddProjection(this IServiceCollection services, Subjects subjects, Func<IServiceProvider, IProjection> create, ProjectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(create);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
        {
            var projection = create(serviceProvider);
            RefuseTransactional(projection);

            return new StartedProjection(store.StartProjection(subjects, projection, options, cancellationToken), Created: null);
        });
    }

    /// <summary>
    /// Registers a resumable projection that runs as long as the application does, as
    /// <see cref="AddProjection{TProjection}"/> does, but from its checkpoint on, as
    /// <see cref="Store.StartResumableProjection"/> starts it.
    /// </summary>
    /// <typeparam name="TProjection">The type of the projection.</typeparam>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="subjects"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddResumableProjection<TProjection>(this IServiceCollection services, Subjects subjects, ProjectionOptions? options = null)
        where TProjection : class, IResumableProjection
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
        {
            RefuseTransactional(typeof(TProjection));

            return StartHeldOrCreated<TProjection>(serviceProvider, projection =>
            {
                RefuseTransactional(projection);

                return store.StartResumableProjection(subjects, projection, options, cancellationToken);
            });
        });
    }

    /// <summary>
    /// Registers a resumable projection that runs as long as the application does, as
    /// <see cref="AddResumableProjection{TProjection}"/> does, but creates it with the given
    /// function, which is called once the application starts, with the root of the container.
    /// </summary>
    /// <remarks>
    /// The projection it returns is not disposed of, since it may be one that the container holds,
    /// which disposes of it itself.
    /// </remarks>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="create">The function that creates the projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/>, <paramref name="subjects"/>, or <paramref name="create"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddResumableProjection(this IServiceCollection services, Subjects subjects, Func<IServiceProvider, IResumableProjection> create, ProjectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(create);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
        {
            var projection = create(serviceProvider);
            RefuseTransactional(projection);

            return new StartedProjection(store.StartResumableProjection(subjects, projection, options, cancellationToken), Created: null);
        });
    }

    /// <summary>
    /// Registers a transactional projection that runs as long as the application does, as
    /// <see cref="AddProjection{TProjection}"/> does, but in transactions, as
    /// <see cref="Store.StartTransactionalProjection"/> starts it.
    /// </summary>
    /// <typeparam name="TProjection">The type of the projection.</typeparam>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="subjects"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddTransactionalProjection<TProjection>(this IServiceCollection services, Subjects subjects, ProjectionOptions? options = null)
        where TProjection : class, ITransactionalProjection
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
            StartHeldOrCreated<TProjection>(serviceProvider, projection => store.StartTransactionalProjection(subjects, projection, options, cancellationToken)));
    }

    /// <summary>
    /// Registers a transactional projection that runs as long as the application does, as
    /// <see cref="AddTransactionalProjection{TProjection}"/> does, but creates it with the given
    /// function, which is called once the application starts, with the root of the container.
    /// </summary>
    /// <remarks>
    /// The projection it returns is not disposed of, since it may be one that the container holds,
    /// which disposes of it itself.
    /// </remarks>
    /// <param name="services">The services to add the projection to.</param>
    /// <param name="subjects">The subjects whose events to apply.</param>
    /// <param name="create">The function that creates the projection.</param>
    /// <param name="options">The options of the projection, or <see langword="null"/> for the defaults.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/>, <paramref name="subjects"/>, or <paramref name="create"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="options"/> hold a name that is empty.</exception>
    public static IServiceCollection AddTransactionalProjection(this IServiceCollection services, Subjects subjects, Func<IServiceProvider, ITransactionalProjection> create, ProjectionOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(create);

        return services.AddProjectionRun(options, (serviceProvider, store, cancellationToken) =>
            new StartedProjection(store.StartTransactionalProjection(subjects, create(serviceProvider), options, cancellationToken), Created: null));
    }

    // A projection that is transactional as well is refused with a message of its own here, rather
    // than with the one of StartProjection, since the application registers it rather than starting
    // it, and with no parameter, since nothing that the application hands over holds it. Its type
    // is checked as soon as it is known: the type it is registered with before the kit creates one,
    // so that the kit never creates a projection that it cannot start, which nothing would dispose
    // of, and the type of the projection that a function creates or that the container holds,
    // which may be derived from the type it is registered with.
    private static void RefuseTransactional(Type projection)
    {
        if (typeof(ITransactionalProjection).IsAssignableFrom(projection))
        {
            throw new ArgumentException(Projection.TransactionalAsWell("registering it like this", "use AddTransactionalProjection instead"));
        }
    }

    // A projection that is null is left to the store, which refuses it as it refuses any other.
    private static void RefuseTransactional(object projection)
    {
        if (projection is not null)
        {
            RefuseTransactional(projection.GetType());
        }
    }

    // The projection that the container holds, which the container disposes of, or one that is
    // created with the services its constructor needs, which nothing but the kit knows, so the kit
    // disposes of it once its run has ended.
    private static StartedProjection StartHeldOrCreated<TProjection>(IServiceProvider serviceProvider, Func<TProjection, ProjectionRun> start)
        where TProjection : class
    {
        if (serviceProvider.GetService<TProjection>() is { } held)
        {
            return new StartedProjection(start(held), Created: null);
        }

        var created = ActivatorUtilities.CreateInstance<TProjection>(serviceProvider);

        return new StartedProjection(start(created), Created: created);
    }

    // All projections share one hosted service and one list of runs, however many are registered.
    private static IServiceCollection AddProjectionRun(this IServiceCollection services, ProjectionOptions? options, Func<IServiceProvider, Store, CancellationToken, StartedProjection> start)
    {
        ProjectionOptions.ThrowIfInvalid(options);

        services.AddSingleton(new ProjectionRegistration(options?.Name, start));
        services.TryAddSingleton(_ => new ProjectionRuns());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ProjectionHostedService>());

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
