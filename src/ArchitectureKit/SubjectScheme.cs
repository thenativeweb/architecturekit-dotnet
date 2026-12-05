using System;
using System.Buffers;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace ArchitectureKit;

/// <summary>
/// Describes how a subject is composed, out of literal segments and placeholders in braces, as in
/// <c>/tenant/{tenant}/workshop/{workshop}</c>.
/// </summary>
/// <remarks>
/// <para>
/// A scheme works in both directions: <see cref="Build"/> composes a subject from values, and
/// <see cref="TryMatch"/> takes one apart again, or <see cref="TryGetValue"/> takes a single value
/// out of it, which a projection needs to recover the ID that the events themselves do not carry.
/// </para>
/// <para>
/// EventSourcingDB allows only ASCII letters and digits, underscores, and hyphens in a segment of
/// a subject, so this is what the literal segments of a pattern and the values of its placeholders
/// may contain. The names of its placeholders follow the same rule, so that a typo, such as a
/// brace too many, is not taken for a name.
/// </para>
/// </remarks>
public sealed class SubjectScheme
{
    private const string AllowedCharacters = "A-Z, a-z, 0-9, underscores, and hyphens";

    private static readonly SearchValues<char> _subjectCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_-");

    // The segments of the pattern, with each placeholder as null, since its name is kept in the
    // placeholders, in the order of the values.
    private readonly string?[] _literals;

    private readonly string[] _placeholders;

    /// <summary>
    /// Initializes a scheme from its pattern, as in <c>/tenant/{tenant}/workshop/{workshop}</c>.
    /// </summary>
    /// <remarks>
    /// A malformed pattern is a programming error, including one with a literal segment or a
    /// placeholder name that contains a character EventSourcingDB does not allow in a subject.
    /// </remarks>
    /// <param name="pattern">The pattern of the subjects.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pattern"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="pattern"/> is malformed.</exception>
    public SubjectScheme(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        if (!pattern.StartsWith('/'))
        {
            throw new ArgumentException($"The subject pattern {Quoted.Of(pattern)} must start with a slash.", nameof(pattern));
        }

        var segments = pattern[1..].Split('/');
        var literals = new string?[segments.Length];
        var placeholders = new List<string>();

        for (var index = 0; index < segments.Length; index++)
        {
            var segment = segments[index];

            if (segment.Length == 0)
            {
                throw new ArgumentException($"The subject pattern {Quoted.Of(pattern)} has an empty segment.", nameof(pattern));
            }

            if (!segment.StartsWith('{'))
            {
                if (segment.AsSpan().ContainsAny('{', '}'))
                {
                    throw MalformedSegment(pattern, segment);
                }

                if (!HasOnlySubjectCharacters(segment))
                {
                    throw new ArgumentException(
                        $"The segment {Quoted.Of(segment)} in the subject pattern {Quoted.Of(pattern)} may only contain {AllowedCharacters}.",
                        nameof(pattern));
                }

                literals[index] = segment;
                continue;
            }

            // A placeholder is a whole segment in a single pair of braces, so a brace anywhere
            // else, as in "{id}}" or "{{id}}", is a mistake.
            var isClosed = segment.EndsWith('}');
            var name = isClosed ? segment[1..^1] : segment[1..];

            if (!isClosed || name.AsSpan().ContainsAny('{', '}'))
            {
                throw MalformedSegment(pattern, segment);
            }

            if (name.Length == 0)
            {
                throw new ArgumentException($"The subject pattern {Quoted.Of(pattern)} has an unnamed placeholder.", nameof(pattern));
            }

            if (!HasOnlySubjectCharacters(name))
            {
                throw new ArgumentException(
                    $"The placeholder {Quoted.Of(name)} in the subject pattern {Quoted.Of(pattern)} may only contain {AllowedCharacters}.",
                    nameof(pattern));
            }

            if (placeholders.Contains(name))
            {
                throw new ArgumentException(
                    $"The subject pattern {Quoted.Of(pattern)} uses the placeholder {Quoted.Of(name)} twice.",
                    nameof(pattern));
            }

            placeholders.Add(name);
        }

        Pattern = pattern;
        _literals = literals;
        _placeholders = [.. placeholders];
        Placeholders = Array.AsReadOnly(_placeholders);

        // The root is the same for every call, so it is composed once.
        var rootLiterals = _literals.TakeWhile(literal => literal is not null);
        Root = $"/{string.Join('/', rootLiterals)}";
    }

    /// <summary>
    /// Gets the pattern the scheme was initialized from.
    /// </summary>
    public string Pattern { get; }

    /// <summary>
    /// Gets the subject that every subject of the scheme lies under: the literal segments before
    /// the first placeholder, as <c>/tenant</c> for <c>/tenant/{tenant}/workshop/{workshop}</c>,
    /// or <c>/</c> if the pattern starts with a placeholder.
    /// </summary>
    /// <remarks>
    /// Reading or observing recursively from it yields the events of all subjects the scheme
    /// describes, and possibly of others under the same root, which <see cref="TryMatch"/> tells
    /// apart.
    /// </remarks>
    public string Root { get; }

    /// <summary>
    /// Gets the names of the placeholders, in the order <see cref="Build"/> expects their values.
    /// </summary>
    public IReadOnlyList<string> Placeholders { get; }

    /// <summary>
    /// Composes a subject. The values fill the placeholders in the order they appear in the
    /// pattern.
    /// </summary>
    /// <remarks>
    /// A wrong number of values, or a value that <see cref="Check"/> refuses, such as an empty one
    /// or one with a slash or a dot, is a programming error. Values that come from outside, such
    /// as an ID in a request, may well be like that, so check them with <see cref="Check"/> or
    /// compose the subject with <see cref="TryBuild"/>.
    /// </remarks>
    /// <param name="values">The values of the placeholders.</param>
    /// <returns>The subject.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentException">The values cannot compose a subject.</exception>
    public string Build(params IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var valueList = values.ToArray();
        if (FindProblem(valueList, isForDeveloper: true) is { } problem)
        {
            throw new ArgumentException(problem, nameof(values));
        }

        return Compose(valueList);
    }

    /// <summary>
    /// Tries to compose a subject from values that come from outside, such as an ID in a request.
    /// </summary>
    /// <param name="values">The values of the placeholders.</param>
    /// <param name="subject">The subject, if the values can compose one.</param>
    /// <param name="problem">What is wrong with the values otherwise, as <see cref="Check"/> describes it.</param>
    /// <returns>Whether the values can compose a subject.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    public bool TryBuild(IEnumerable<string> values, [NotNullWhen(true)] out string? subject, [NotNullWhen(false)] out string? problem)
    {
        ArgumentNullException.ThrowIfNull(values);

        var valueList = values.ToArray();
        problem = FindProblem(valueList, isForDeveloper: false);
        subject = problem is null ? Compose(valueList) : null;

        return problem is null;
    }

    /// <summary>
    /// Tells whether the values can compose a subject: one per placeholder, none of them empty,
    /// and each made only of the characters EventSourcingDB allows in a segment of a subject,
    /// which are A-Z, a-z, 0-9, underscores, and hyphens. It is what <see cref="Build"/> insists
    /// on, as a result rather than an exception, for values that come from outside.
    /// </summary>
    /// <remarks>
    /// The description may reach the caller of an API, so it names the placeholder of a value,
    /// but not the pattern, as in: The value for 'id' must not be empty. A missing value counts as
    /// an empty one.
    /// </remarks>
    /// <param name="values">The values of the placeholders.</param>
    /// <returns>Null if the values can compose a subject, and a description of what is wrong with them otherwise.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    public string? Check(params IEnumerable<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        return FindProblem(values.ToArray(), isForDeveloper: false);
    }

    /// <summary>
    /// Tries to take a subject apart into the values of its placeholders.
    /// </summary>
    /// <remarks>
    /// A subject that does not follow the pattern is an ordinary case for a projection that reads
    /// recursively across several schemes. A subject with a value that <see cref="Check"/>
    /// refuses does not follow it either, so that only what <see cref="Build"/> composes is taken
    /// apart.
    /// </remarks>
    /// <param name="subject">The subject to take apart.</param>
    /// <param name="values">The value of every placeholder, by its name, if the subject follows the pattern.</param>
    /// <returns>Whether the subject follows the pattern.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> is null.</exception>
    public bool TryMatch(string subject, [NotNullWhen(true)] out IReadOnlyDictionary<string, string>? values)
    {
        ArgumentNullException.ThrowIfNull(subject);

        values = null;
        if (!subject.StartsWith('/'))
        {
            return false;
        }

        var parts = subject[1..].Split('/');
        if (parts.Length != _literals.Length)
        {
            return false;
        }

        var matched = new Dictionary<string, string>(_placeholders.Length);
        var next = 0;

        for (var index = 0; index < parts.Length; index++)
        {
            var part = parts[index];

            if (_literals[index] is { } literal)
            {
                if (!string.Equals(part, literal, StringComparison.Ordinal))
                {
                    return false;
                }

                continue;
            }

            if (part.Length == 0 || !HasOnlySubjectCharacters(part))
            {
                return false;
            }

            matched[_placeholders[next]] = part;
            next++;
        }

        values = matched;

        return true;
    }

    /// <summary>
    /// Tries to take the value of a single placeholder out of a subject. To take several values
    /// out of the same subject, use <see cref="TryMatch"/>.
    /// </summary>
    /// <remarks>
    /// A placeholder that the pattern does not have, such as one with a typo, is a programming
    /// error, whatever the subject is.
    /// </remarks>
    /// <param name="subject">The subject to take the value out of.</param>
    /// <param name="placeholder">The name of the placeholder.</param>
    /// <param name="value">The value of the placeholder, if the subject follows the pattern.</param>
    /// <returns>Whether the subject follows the pattern.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="subject"/> or <paramref name="placeholder"/> is null.</exception>
    /// <exception cref="ArgumentException">The pattern has no placeholder named <paramref name="placeholder"/>.</exception>
    public bool TryGetValue(string subject, string placeholder, [NotNullWhen(true)] out string? value)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(placeholder);

        if (!_placeholders.Contains(placeholder))
        {
            throw new ArgumentException(
                $"The subject pattern {Quoted.Of(Pattern)} has no placeholder {Quoted.Of(placeholder)}.",
                nameof(placeholder));
        }

        value = TryMatch(subject, out var values) ? values[placeholder] : null;

        return value is not null;
    }

    // Describes what is wrong with the values, for Check, or for Build if isForDeveloper is set,
    // in which case the description names the pattern as well.
    private string? FindProblem(string[] values, bool isForDeveloper)
    {
        if (values.Length != _placeholders.Length)
        {
            var needing = isForDeveloper ? $"The subject pattern {Quoted.Of(Pattern)}" : "The subject";

            return $"{needing} needs {_placeholders.Length} value(s), but got {values.Length}.";
        }

        var inPattern = isForDeveloper ? $" in the subject pattern {Quoted.Of(Pattern)}" : string.Empty;

        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            var placeholder = Quoted.Of(_placeholders[index]);

            if (string.IsNullOrEmpty(value))
            {
                return $"The value for {placeholder}{inPattern} must not be empty.";
            }

            if (!HasOnlySubjectCharacters(value))
            {
                return $"The value {Quoted.Of(value)} for {placeholder}{inPattern} may only contain {AllowedCharacters}.";
            }
        }

        return null;
    }

    private string Compose(string[] values)
    {
        var segments = new string[_literals.Length];
        var next = 0;

        for (var index = 0; index < segments.Length; index++)
        {
            if (_literals[index] is { } literal)
            {
                segments[index] = literal;
                continue;
            }

            segments[index] = values[next];
            next++;
        }

        return $"/{string.Join('/', segments)}";
    }

    private static ArgumentException MalformedSegment(string pattern, string segment) =>
        new($"The segment {Quoted.Of(segment)} in the subject pattern {Quoted.Of(pattern)} is malformed.", nameof(pattern));

    private static bool HasOnlySubjectCharacters(string segment) =>
        !segment.AsSpan().ContainsAnyExcept(_subjectCharacters);
}
