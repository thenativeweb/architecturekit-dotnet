using System;

namespace ArchitectureKit;

/// <summary>
/// Names the subjects that a read or a projection reads: a subject together with every subject
/// below it, from <see cref="Tree"/>, or a subject alone, from <see cref="Exact"/>.
/// </summary>
/// <remarks>
/// There is deliberately no default, since the database reads a subject alone unless it is told
/// otherwise, and either choice would be the wrong one for some reads.
/// </remarks>
public sealed record Subjects
{
    // The constructor is private, so that every instance comes from one of the factories, which
    // check the subject.
    private Subjects(string subject, bool isTree)
    {
        Subject = subject;
        IsTree = isTree;
    }

    /// <summary>
    /// Gets the subject.
    /// </summary>
    public string Subject { get; }

    /// <summary>
    /// Gets whether the subjects below <see cref="Subject"/> are read as well.
    /// </summary>
    public bool IsTree { get; }

    /// <summary>
    /// Names a subject together with every subject below it, such as <c>/books</c> with
    /// <c>/books/42</c>. The subject <c>/</c> names all subjects.
    /// </summary>
    /// <param name="subject">The subject.</param>
    /// <returns>The subjects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="subject"/> does not start with a slash.</exception>
    public static Subjects Tree(string subject) => new(Checked(subject), isTree: true);

    /// <summary>
    /// Names a subject alone, without the subjects below it.
    /// </summary>
    /// <param name="subject">The subject.</param>
    /// <returns>The subjects.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="subject"/> does not start with a slash.</exception>
    public static Subjects Exact(string subject) => new(Checked(subject), isTree: false);

    // Only the leading slash is checked, as in the other languages of ArchitectureKit: it tells a
    // subject from a mistake such as a missing slash, while the database judges everything else
    // about a subject when it is read. The subject of LowerBound.FromLatestEvent is checked the
    // same way.
    internal static string Checked(string subject)
    {
        ArgumentNullException.ThrowIfNull(subject);

        if (!subject.StartsWith('/'))
        {
            throw new ArgumentException($"The subject {Quoted.Of(subject)} must start with a slash.", nameof(subject));
        }

        return subject;
    }
}
