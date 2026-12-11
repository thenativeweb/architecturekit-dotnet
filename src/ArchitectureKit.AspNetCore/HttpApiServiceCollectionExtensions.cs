using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Registers the HTTP API of ArchitectureKit with the container of an application.
/// </summary>
public static class HttpApiServiceCollectionExtensions
{
    /// <summary>
    /// Registers the function that determines who is asking, as a user of the type
    /// <typeparamref name="TUser"/>, for the commands and queries of the HTTP API, and for
    /// <see cref="HttpApi.UserOfAsync{TUser}(Microsoft.AspNetCore.Http.HttpContext)"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The function receives the request, and the token of
    /// <see cref="HttpContext.RequestAborted"/>. It throws an <see cref="UnauthorizedException"/>
    /// for a caller that it cannot determine, which is answered with 401. Any other exception keeps
    /// its status: if the session store is down, for example, the function says so with a
    /// <see cref="TransientException"/>, which is answered with 503, rather than sending the caller
    /// off to sign in again. An exception without a status of its own is a programming error,
    /// which is answered with 500.
    /// </para>
    /// <para>
    /// A user is determined before the body of a request is read, so a request for which the
    /// function fails never reaches a command or a query. Two ways of determining a user are two
    /// user types, so there is at most one function per type.
    /// </para>
    /// </remarks>
    /// <typeparam name="TUser">The type of the user.</typeparam>
    /// <param name="services">The services to add the function to.</param>
    /// <param name="userFrom">The function that determines the user of a request.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="services"/> or <paramref name="userFrom"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A function that determines a user of the type <typeparamref name="TUser"/> is already
    /// registered.
    /// </exception>
    public static IServiceCollection AddHttpApi<TUser>(this IServiceCollection services, Func<HttpContext, CancellationToken, Task<TUser>> userFrom)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(userFrom);

        // A second function would silently take the place of the first, so that requests would be
        // served with users that another part of the application determines.
        if (services.Any(descriptor => descriptor.ServiceType == typeof(UserFunction<TUser>)))
        {
            throw new InvalidOperationException($"The HTTP API already has a function that determines a user of type '{TypeNames.Of(typeof(TUser))}'.");
        }

        return services.AddSingleton(new UserFunction<TUser>(userFrom));
    }

    /// <summary>
    /// Registers the HTTP API for an application without users: every request is served, and
    /// commands and queries receive <see cref="NoUser"/> as their user.
    /// </summary>
    /// <param name="services">The services to add the API to.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">The API for an application without users is already registered.</exception>
    public static IServiceCollection AddPublicHttpApi(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services.AddHttpApi((_, _) => Task.FromResult(default(NoUser)));
    }

    /// <summary>
    /// Registers a handler for the middleware of <c>UseExceptionHandler</c> that answers an
    /// exception which a handler of your own does not catch, as
    /// <see cref="HttpApi.RespondErrorAsync"/> does: with the status that the exception stands for,
    /// and a message in the format of the kit.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Add the middleware with <c>app.UseExceptionHandler()</c>. The commands and queries of the
    /// HTTP API answer their failures themselves, so the handler is for handlers of your own, such
    /// as a stream, a download, or a page, which then may throw rather than catch an exception and
    /// answer it with <see cref="HttpApi.RespondErrorAsync"/>.
    /// </para>
    /// <para>
    /// The handler answers every exception, so register handlers of your own before it, which then
    /// get an exception first. It logs a failure as <see cref="HttpApi.RespondErrorAsync"/> does,
    /// with the method and the route of the request, and ASP.NET Core leaves the logging of an
    /// exception that a handler answered to it.
    /// </para>
    /// <para>
    /// The middleware does not start without a handler or a path in its options, unless
    /// ProblemDetails are registered, which would change other answers of the application as well.
    /// So a handler of its own is set there, which never runs, since the handler of the kit answers
    /// first, but only if the application has set neither a handler nor a path itself.
    /// </para>
    /// </remarks>
    /// <param name="services">The services to add the handler to.</param>
    /// <returns>The services, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddHttpApiExceptionHandler(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddExceptionHandler<HttpApiExceptionHandler>();

        // A post-configuration runs after every configuration of the application, whatever the
        // order of their registration, so the options of the application are kept.
        services.PostConfigure<ExceptionHandlerOptions>(options =>
        {
            if (options.ExceptionHandler is null && !options.ExceptionHandlingPath.HasValue)
            {
                options.ExceptionHandler = _ => Task.CompletedTask;
            }
        });

        return services;
    }
}
