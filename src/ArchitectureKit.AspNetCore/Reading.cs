using System;
using Microsoft.AspNetCore.Http;

namespace ArchitectureKit.AspNetCore;

/// <summary>
/// Says how a query reads the view that it answers from: whether it waits for the revision that
/// the caller names in <c>Wait-For-Revision</c> (see <see cref="HttpApi.WaitForRevisionHeader"/>),
/// and whether its answer says which revision of the view it shows.
/// </summary>
/// <remarks>
/// Create one with <see cref="Revisioned"/> or <see cref="Awaiting"/>. A reading is either
/// revisioned or awaiting, and only a revisioned one varies, which its types make sure of.
/// </remarks>
public abstract class Reading
{
    // Only the kit creates readings, so that each one is one of the forms that the factories
    // describe.
    private protected Reading(IRevisioned view, TimeSpan wait, bool isRevisioned, Func<HttpContext, string>? varies)
    {
        View = view;
        Wait = wait;
        IsRevisioned = isRevisioned;
        Varies = varies;
    }

    internal IRevisioned View { get; }

    internal TimeSpan Wait { get; }

    internal bool IsRevisioned { get; }

    internal Func<HttpContext, string>? Varies { get; }

    /// <summary>
    /// Reads a view that the answer names the revision of, in the header <c>Revision</c> (see
    /// <see cref="HttpApi.RevisionHeader"/>), together with a tag, so that a caller can ask with
    /// <c>If-None-Match</c> whether the answer has changed since, and gets <c>304 Not Modified</c>
    /// if it has not.
    /// </summary>
    /// <remarks>
    /// Before the query is answered, it waits for the revision that the caller names in
    /// <c>Wait-For-Revision</c>, for at most the given time, and then answers with the view as it
    /// is, as <see cref="HttpApi.AwaitAsync"/> does.
    /// </remarks>
    /// <param name="view">The view that the query answers from.</param>
    /// <param name="wait">
    /// The longest time to wait for the revision that the caller names, or <see langword="null"/>
    /// for <see cref="HttpApi.DefaultWait"/>.
    /// </param>
    /// <returns>The reading, which may vary further.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="wait"/> is negative, or longer than .NET waits for, which is 2^32-2
    /// milliseconds.
    /// </exception>
    public static RevisionedReading Revisioned(IRevisioned view, TimeSpan? wait = null)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new RevisionedReading(view, Checked(wait));
    }

    /// <summary>
    /// Reads a view after waiting for the revision that the caller names in
    /// <c>Wait-For-Revision</c>, for at most the given time, without naming the revision of the
    /// view in the answer, such as for an answer that does not show the view as a whole.
    /// </summary>
    /// <param name="view">The view that the query answers from.</param>
    /// <param name="wait">
    /// The longest time to wait for the revision that the caller names, or <see langword="null"/>
    /// for <see cref="HttpApi.DefaultWait"/>.
    /// </param>
    /// <returns>The reading.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="wait"/> is negative, or longer than .NET waits for, which is 2^32-2
    /// milliseconds.
    /// </exception>
    public static Reading Awaiting(IRevisioned view, TimeSpan? wait = null)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new FinishedReading(view, Checked(wait), isRevisioned: false, varies: null);
    }

    // No wait at all is allowed, and answers with the view as it is. A longer wait than .NET keeps
    // is refused when the reading is created, rather than on every request.
    private static TimeSpan Checked(TimeSpan? wait)
    {
        var checkedWait = wait ?? HttpApi.DefaultWait;
        ArgumentOutOfRangeException.ThrowIfLessThan(checkedWait, TimeSpan.Zero, nameof(wait));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(checkedWait, Waiting.Longest, nameof(wait));

        return checkedWait;
    }

    // A reading that takes no further options.
    private protected sealed class FinishedReading(IRevisioned view, TimeSpan wait, bool isRevisioned, Func<HttpContext, string>? varies)
        : Reading(view, wait, isRevisioned, varies);
}

/// <summary>
/// A reading of a view that the answer names the revision of, created with
/// <see cref="Reading.Revisioned"/>, which may vary further.
/// </summary>
public sealed class RevisionedReading : Reading
{
    // Not a primary constructor, since that would be public, and only Reading.Revisioned creates
    // a revisioned reading, after checking its arguments.
    internal RevisionedReading(IRevisioned view, TimeSpan wait)
        : base(view, wait, isRevisioned: true, varies: null)
    {
    }

    /// <summary>
    /// Lets the tag of the answer vary with something of the request that the query does not hold,
    /// but that changes the answer, such as the language that the caller asks for, so that the
    /// answer in one language is not taken for the one in another.
    /// </summary>
    /// <param name="varies">Returns what the answer varies with.</param>
    /// <returns>The reading.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="varies"/> is <see langword="null"/>.</exception>
    public Reading Varying(Func<HttpContext, string> varies)
    {
        ArgumentNullException.ThrowIfNull(varies);

        return new FinishedReading(View, Wait, isRevisioned: true, varies);
    }
}
