using System;

namespace ArchitectureKit;

/// <summary>
/// A query that expected one item found several (see
/// <see cref="QueryExtensions.SingleItemAsync{T}(System.Collections.Generic.IAsyncEnumerable{T}, System.Threading.CancellationToken)"/>).
/// </summary>
/// <remarks>
/// It belongs to no category, like <see cref="NoItemsException"/>. Unlike that, it usually means
/// that the query asks for the wrong thing, such as by a value that more than one item shares, so
/// it is rather a failure of the application than an answer for the caller. Its text names neither
/// the kit nor a sequence either.
/// </remarks>
public class TooManyItemsException : Exception
{
    private const string DefaultMessage = "There is more than one item.";

    public TooManyItemsException()
        : base(DefaultMessage)
    {
    }

    public TooManyItemsException(string message)
        : base(message)
    {
    }

    public TooManyItemsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
