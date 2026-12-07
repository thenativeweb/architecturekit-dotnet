using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    /// <see cref="HttpApi.UserOfAsync{TUser}"/>.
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
}
