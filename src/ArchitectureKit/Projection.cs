using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit;

/// <summary>
/// Creates projections.
/// </summary>
public static class Projection
{
    /// <summary>
    /// Creates a projection from a function, which applies every event, as it is stored. The
    /// projection keeps no checkpoint, so it is rebuilt from the first event every time it starts.
    /// </summary>
    /// <param name="apply">The function that applies an event.</param>
    /// <returns>The projection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="apply"/> is null.</exception>
    public static IProjection From(Func<Event, CancellationToken, Task> apply)
    {
        ArgumentNullException.ThrowIfNull(apply);

        return new FunctionProjection(apply);
    }

    private sealed class FunctionProjection(Func<Event, CancellationToken, Task> apply) : IProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => apply(@event, cancellationToken);
    }
}
