using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// A view that knows how far its projection has come, which lets a reader wait for a revision
/// instead of polling, for example for the events a command wrote (see
/// <see cref="RevisionedExtensions.WaitForWrittenAsync"/>). <see cref="InMemoryView{TKey, TItem}"/>
/// is one.
/// </summary>
/// <remarks>
/// A command says "I decided on this revision", and a query says "I want to see at least this
/// revision". Together they let a caller read its own writes without guessing how long a projection
/// takes.
/// </remarks>
public interface IRevisioned
{
    /// <summary>
    /// Returns the last event the view has seen. A view that keeps its revision elsewhere, such as
    /// in a database, reads it with the token. An exception means that the revision could not be
    /// read, so that a reader fails rather than taking a view that could not be asked for one that
    /// has seen nothing.
    /// </summary>
    /// <param name="cancellationToken">The token to stop reading with.</param>
    /// <returns>The ID of the last event the view has seen, or <see langword="null"/> while it has seen none.</returns>
    Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes once the view has reached the given revision, at once if it has already.
    /// </summary>
    /// <param name="revision">The revision to wait for, or <see langword="null"/> for none, which every view has reached.</param>
    /// <param name="cancellationToken">The token to stop waiting with.</param>
    /// <returns>A task that completes once the view has reached the revision.</returns>
    /// <exception cref="NotARevisionException"><paramref name="revision"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the view reached the revision.</exception>
    Task WaitForAsync(string? revision, CancellationToken cancellationToken = default);
}
