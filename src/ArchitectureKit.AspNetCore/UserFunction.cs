using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

// The function that determines a user of a type, as the container holds it. It is a type of its
// own for every user type, rather than a bare delegate, so that the container holds at most one per
// type, and finds it by the user type alone.
internal sealed class UserFunction<TUser>(Func<HttpContext, CancellationToken, Task<TUser>> userFrom)
{
    public Task<TUser> UserFromAsync(HttpContext httpContext) => userFrom(httpContext, httpContext.RequestAborted);
}
