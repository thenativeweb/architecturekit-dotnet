using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ArchitectureKit.Tests;

public class QueryExtensionsTests
{
    private static readonly Func<Book, bool> IsDune = book => book.Year == 1965;

    [Fact]
    public async Task ReportsWhetherThereWasAFirstItem()
    {
        var (isFound, first) = await Cursor.Counting().FirstItemAsync(TestContext.Current.CancellationToken);

        Assert.True(isFound);
        Assert.Equal("Neuromancer", first.Title);

        var (isFoundInNothing, firstOfNothing) = await Cursor.Counting().Where(book => false).FirstItemAsync(TestContext.Current.CancellationToken);

        Assert.False(isFoundInNothing);
        Assert.Null(firstOfNothing);
    }

    // The default value of a value type may be an item, so whether there was one cannot be told by
    // the item.
    [Fact]
    public async Task TellsAFirstItemThatIsTheDefaultValueFromNone()
    {
        Assert.Equal((true, 0), await new[] { 0, 1 }.ToAsyncEnumerable().FirstItemAsync(TestContext.Current.CancellationToken));
        Assert.Equal((false, 0), await Array.Empty<int>().ToAsyncEnumerable().FirstItemAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ThrowsTheFailureOfTheViewBeforeTheFirstItem()
    {
        var cursor = Cursor.FailingAt(0);

        var exception = await Assert.ThrowsAsync<TransientException>(() => cursor.FirstItemAsync(TestContext.Current.CancellationToken));

        Assert.Same(cursor.Failure, exception);
    }

    [Fact]
    public async Task DoesNotReadAFailureAfterTheFirstItem()
    {
        var cursor = Cursor.FailingAt(1);

        var (isFound, first) = await cursor.FirstItemAsync(TestContext.Current.CancellationToken);

        Assert.True(isFound);
        Assert.Equal("Neuromancer", first.Title);
        Assert.Equal(1, cursor.Pulled);
    }

    // An application may hand the exception on to a caller, so its text speaks of items, not of
    // the kit or of a sequence.
    [Fact]
    public void SaysWhatItFoundWithoutTheNameOfTheKit()
    {
        Assert.Equal("There are no items.", new NoItemsException().Message);
        Assert.Equal("There is more than one item.", new TooManyItemsException().Message);
    }

    [Fact]
    public async Task InsistsOnExactlyOneItem()
    {
        var only = await Cursor.Counting().Where(IsDune).SingleItemAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Dune", only.Title);

        await Assert.ThrowsAsync<NoItemsException>(() => Cursor.Counting().Where(book => false).SingleItemAsync(TestContext.Current.CancellationToken));

        var cursor = Cursor.Counting();

        await Assert.ThrowsAsync<TooManyItemsException>(() => cursor.SingleItemAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, cursor.Pulled);
    }

    [Fact]
    public async Task ThrowsTheFailureOfTheViewRatherThanThatThereAreNoItems()
    {
        var cursor = Cursor.FailingAt(0);

        var exception = await Assert.ThrowsAsync<TransientException>(() => cursor.SingleItemAsync(TestContext.Current.CancellationToken));

        Assert.Same(cursor.Failure, exception);
    }

    // Dune is the only match, but the view fails before it has ended, so it cannot tell whether
    // there is another one.
    [Fact]
    public async Task ThrowsAFailureOfTheViewAfterTheOneItem()
    {
        var cursor = Cursor.FailingAt(2);

        var exception = await Assert.ThrowsAsync<TransientException>(() => cursor.Where(IsDune).SingleItemAsync(TestContext.Current.CancellationToken));

        Assert.Same(cursor.Failure, exception);
    }

    [Fact]
    public async Task DoesNotReadAFailureAfterTheSecondItem()
    {
        var cursor = Cursor.FailingAt(2);

        await Assert.ThrowsAsync<TooManyItemsException>(() => cursor.SingleItemAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, cursor.Pulled);
    }

    // A view that is asked to stop hands out no more items, which must not read as if there were
    // none.
    [Fact]
    public async Task HandsOnTheCancellationOfTheViewRatherThanThatThereAreNoItems()
    {
        var canceled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Cursor.Counting().Where(book => false).SingleItemAsync(canceled));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Cursor.Counting().FirstItemAsync(canceled));
    }

    // The null-forgiving operator passes what a caller without nullable reference types can pass.
    // The items are checked as soon as a method is called, rather than once its task is awaited,
    // as the operators of LINQ do.
    [Fact]
    public void RefusesNullForTheItemsAtOnce()
    {
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => CallAtOnce(() => QueryExtensions.SingleItemAsync<Book>(null!, TestContext.Current.CancellationToken))).ParamName);
        Assert.Equal("items", Assert.Throws<ArgumentNullException>(() => CallAtOnce(() => QueryExtensions.FirstItemAsync<Book>(null!, TestContext.Current.CancellationToken))).ParamName);
    }

    // Whether a query finds no item, or more than one, is up to what the caller asks for, rather
    // than to the code, the data, or the configuration.
    [Fact]
    public void SortsNoItemsAndTooManyItemsIntoNoCategory()
    {
        foreach (var exception in new Exception[] { new NoItemsException(), new TooManyItemsException() })
        {
            Assert.False(exception is DomainException || exception is TransientException || exception is PermanentException);
        }
    }

    [Fact]
    public void KeepsTheMessageAndTheCauseItIsGiven()
    {
        var cause = new InvalidOperationException("The cause.");

        foreach (var exception in new Exception[] { new NoItemsException("The message.", cause), new TooManyItemsException("The message.", cause) })
        {
            Assert.Equal("The message.", exception.Message);
            Assert.Same(cause, exception.InnerException);
        }

        Assert.Equal("The message.", new NoItemsException("The message.").Message);
        Assert.Equal("The message.", new TooManyItemsException("The message.").Message);
    }

    // Calls a method, and drops its task, so that a test sees whether a mistake fails at once
    // rather than with the task.
    private static void CallAtOnce(Func<Task> call) => _ = call();

    internal sealed record Book(string Title, int Year);

    internal static readonly Book[] Library =
    [
        new("Neuromancer", 1984),
        new("Dune", 1965),
        new("Snow Crash", 1992),
        new("Foundation", 1951),
    ];

    // A view that hands out the library like a cursor of a database which fails at the given
    // position: before the first book for 0, after the last one for the count of the library, and
    // never for -1. It counts every item it hands out, and the failure as well, and stops once it
    // is asked to, as a view in a database does.
    internal sealed class Cursor(int failAt) : IAsyncEnumerable<Book>
    {
        public TransientException Failure { get; } = new("The cursor is lost.");

        public int Pulled { get; private set; }

        public static Cursor FailingAt(int position) => new(position);

        public static Cursor Counting() => new(-1);

        public async IAsyncEnumerator<Book> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            for (var position = 0; position <= Library.Length; position++)
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();

                if (position == failAt)
                {
                    Pulled++;

                    throw Failure;
                }

                if (position == Library.Length)
                {
                    yield break;
                }

                Pulled++;

                yield return Library[position];
            }
        }
    }
}
