using System;
using System.Collections.Generic;
using System.Threading;

namespace ArchitectureKit;

/// <summary>
/// A secondary index of an <see cref="InMemoryView{TKey, TItem}"/>, which finds the items by a
/// value they share, such as the user they belong to. Create it with
/// <see cref="InMemoryView{TKey, TItem}.Index{TValue}"/>.
/// </summary>
/// <typeparam name="TKey">The type of the keys of the view.</typeparam>
/// <typeparam name="TItem">The type of the items of the view.</typeparam>
/// <typeparam name="TValue">The type of the values.</typeparam>
public sealed class InMemoryIndex<TKey, TItem, TValue> : IInMemoryIndex<TKey, TItem>
    where TKey : notnull
    where TItem : class
{
    private readonly InMemoryView<TKey, TItem> _view;

    private readonly Func<TItem, TValue> _valueOf;

    // The keys of the items by value, and the value of every item by key. The index keeps the value
    // of an item rather than taking it from the item again once the item changes or goes, so that
    // removing an item runs no function of the caller that could fail, and so that the index still
    // finds the old value if a change wrote into the item instead of replacing it.
    private readonly Dictionary<Value, HashSet<TKey>> _keys = [];

    private readonly Dictionary<TKey, TValue> _values = [];

    internal InMemoryIndex(InMemoryView<TKey, TItem> view, Func<TItem, TValue> valueOf)
    {
        _view = view;
        _valueOf = valueOf;
    }

    // How many values the index knows, which the tests read to make sure that it forgets a value
    // once no item has it.
    internal int CountOfValues => _keys.Count;

    /// <summary>
    /// Hands out the items with the given value, in the order of the view. Like with
    /// <see cref="InMemoryView{TKey, TItem}.AllAsync"/>, the items are taken when the method is
    /// called, and the view ignores the token.
    /// </summary>
    /// <param name="value">The value, which may be <see langword="null"/>.</param>
    /// <param name="cancellationToken">The token to stop with, which the view ignores.</param>
    /// <returns>The items.</returns>
    public IAsyncEnumerable<TItem> LookupAsync(TValue value, CancellationToken cancellationToken = default) =>
        _view.ItemsWith(() => KeysOf(value));

    /// <summary>
    /// Changes every item with the given value that has not seen the event yet, as
    /// <see cref="InMemoryView{TKey, TItem}.UpdateWhere"/> does.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="value">The value, which may be <see langword="null"/>.</param>
    /// <param name="change">The function that returns the changed item.</param>
    /// <returns>How many items the view changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/> or <paramref name="change"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision, the change returns null, or it changes the key of an item.</exception>
    public int Update<TEvent>(Envelope<TEvent> envelope, TValue value, Func<TItem, TItem> change)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(change);

        return _view.UpdateWith(envelope, () => KeysOf(value), change);
    }

    /// <summary>
    /// Removes every item with the given value that has not seen the event yet, as
    /// <see cref="InMemoryView{TKey, TItem}.DeleteWhere"/> does.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="value">The value, which may be <see langword="null"/>.</param>
    /// <returns>How many items the view removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision.</exception>
    public int Delete<TEvent>(Envelope<TEvent> envelope, TValue value)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return _view.DeleteWith(envelope, () => KeysOf(value));
    }

    Action IInMemoryIndex<TKey, TItem>.File(TKey key, TItem item)
    {
        var value = _valueOf(item);

        return () =>
        {
            Remove(key);
            Add(key, value);
        };
    }

    void IInMemoryIndex<TKey, TItem>.Remove(TKey key) => Remove(key);

    // The following methods expect the lock of the view to be held.
    private IEnumerable<TKey> KeysOf(TValue value) =>
        _keys.TryGetValue(new Value(value), out var keys) ? keys : [];

    private void Add(TKey key, TValue value)
    {
        if (!_keys.TryGetValue(new Value(value), out var keys))
        {
            keys = [];
            _keys[new Value(value)] = keys;
        }

        keys.Add(key);
        _values[key] = value;
    }

    // Forgets a value once no item has it, so that an index over a value that changes, such as a
    // status, does not grow by every value it has ever seen.
    private void Remove(TKey key)
    {
        if (!_values.Remove(key, out var value))
        {
            return;
        }

        var keys = _keys[new Value(value)];
        keys.Remove(key);

        if (keys.Count == 0)
        {
            _keys.Remove(new Value(value));
        }
    }

    // A dictionary takes no null as a key, but an item may lack a value, so the index wraps every
    // value, and a record struct compares null as well.
    private readonly record struct Value(TValue Of);
}

// What the view needs from an index, without knowing the type of its values.
internal interface IInMemoryIndex<TKey, TItem>
    where TKey : notnull
{
    // Takes the value of the item, which runs a function of the caller that may fail, and returns
    // what files the item under it. So a change takes the values for every index before it changes
    // anything, and a failure leaves the view and its indexes as they were.
    Action File(TKey key, TItem item);

    void Remove(TKey key);
}
