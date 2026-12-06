using System;

namespace ArchitectureKit;

/// <summary>
/// Describes an attempt of a projection to read again, after reading failed, which includes a
/// stream that broke off. The observer of <see cref="StoreOptions.ReconnectObserver"/> receives one
/// for every attempt.
/// </summary>
/// <remarks>
/// Only the store creates one, so that it can grow without breaking an observer.
/// </remarks>
public sealed record Reconnect
{
    internal Reconnect(string? projection, string subject, Exception error, TimeSpan delay, int attempt)
    {
        Projection = projection;
        Subject = subject;
        Error = error;
        Delay = delay;
        Attempt = attempt;
    }

    /// <summary>
    /// Gets the name of the projection (see <see cref="ProjectionOptions.Name"/>), or
    /// <see langword="null"/> if it has none, which <see cref="Subject"/> tells it apart by then.
    /// </summary>
    public string? Projection { get; }

    /// <summary>
    /// Gets the subject the projection reads.
    /// </summary>
    public string Subject { get; }

    /// <summary>
    /// Gets why the projection reads again, such as a stream that broke off, which is what a stream
    /// that ended is, since the database never ends one on its own: a load balancer or a proxy in
    /// front of it ends it, or the database restarts.
    /// </summary>
    public Exception Error { get; }

    /// <summary>
    /// Gets how long the projection waits before it reads again.
    /// </summary>
    public TimeSpan Delay { get; }

    /// <summary>
    /// Gets the how-manyth attempt in a row this is, counted from one.
    /// </summary>
    /// <remarks>
    /// It grows together with <see cref="Delay"/>, and starts over with it once the projection has
    /// applied an event, or has followed the stream for longer than the initial delay, even if no
    /// event arrived. So it stays at one while every stream ends only after that, as when a load
    /// balancer ends long-lived connections regularly. <see cref="ProjectionStatus.Attempts"/>
    /// counts differently: it starts over whenever the projection has caught up.
    /// </remarks>
    public int Attempt { get; }
}
