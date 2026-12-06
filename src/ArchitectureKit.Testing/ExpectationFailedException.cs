using System;

namespace ArchitectureKit.Testing;

/// <summary>
/// An expectation of a test did not hold, such as the events that <see cref="Decision{TCommand, TState}.ThenEvents"/>
/// expects, or the history that <see cref="Fixture.Given"/> builds a state from.
/// </summary>
/// <remarks>
/// It fails the test in every test framework, since it is thrown like the exceptions of their
/// assertions. xUnit reports it as a failed assertion rather than as an error, like one of its own.
/// </remarks>
public class ExpectationFailedException : Exception, IAssertionException
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    public ExpectationFailedException()
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What did not hold.</param>
    public ExpectationFailedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What did not hold.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public ExpectationFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
