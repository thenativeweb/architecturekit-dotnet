using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ArchitectureKit.AspNetCore;

// The function that determines a user of a type, as the container holds it. It is a type of its
// own for every user type, rather than a bare delegate, so that the container holds at most one per
// type, and finds it by the user type alone.
internal sealed class UserFunction<TUser>(Func<HttpContext, CancellationToken, Task<TUser>> userFrom)
{
    // Determining the user and mapping a command both need the function, and fail with the same
    // text without it.
    public static UserFunction<TUser> Of(IServiceProvider services) =>
        services.GetService<UserFunction<TUser>>()
            ?? throw new InvalidOperationException(
                $"The HTTP API has no function that determines a user of type '{TypeNames.Of(typeof(TUser))}'; register one with AddHttpApi, or with AddPublicHttpApi for an application without users.");

    public Task<TUser> UserFromAsync(HttpContext httpContext) => userFrom(httpContext, httpContext.RequestAborted);
}
