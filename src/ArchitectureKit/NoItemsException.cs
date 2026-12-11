using System;

namespace ArchitectureKit;

/// <summary>
/// A query that expected an item found none (see
/// <see cref="QueryExtensions.SingleItemAsync{T}(System.Collections.Generic.IAsyncEnumerable{T}, System.Threading.CancellationToken)"/>).
/// </summary>
/// <remarks>
/// It belongs to no category, since whether there is an item is up to what the caller asks for,
/// rather than to the code, the data, or the configuration. An application may hand it on to a
/// caller, as an answer that there is nothing, so its text names neither the kit nor a sequence.
/// </remarks>
public class NoItemsException : Exception
{
    private const string DefaultMessage = "There are no items.";

    /// <summary>
    /// Creates the exception with the message <c>There are no items.</c>
    /// </summary>
    public NoItemsException()
        : base(DefaultMessage)
    {
    }

    /// <summary>
    /// Creates the exception with the given message.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    public NoItemsException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with the given message and the exception that caused it.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The exception that caused it.</param>
    public NoItemsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
