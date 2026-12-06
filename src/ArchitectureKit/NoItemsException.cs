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

    public NoItemsException()
        : base(DefaultMessage)
    {
    }

    public NoItemsException(string message)
        : base(message)
    {
    }

    public NoItemsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
