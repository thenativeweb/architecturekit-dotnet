using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit;

/// <summary>
/// Holds the items of a read model in memory, each under a key of its own. It is the one view the
/// kit ships, and since it keeps no checkpoint, its projection is rebuilt on every start.
/// </summary>
/// <remarks>
/// <para>
/// Every item carries a revision of its own, which is the ID of the last event that changed it. An
/// event that is not newer than the item it is about is skipped, so that applying the same event
/// twice changes nothing, as long as the item is still there. The view forgets the revision of an
/// item it removes, so an event that adds the item, applied again after a later event has removed
/// it, adds it again. A projection that is rebuilt applies every event once, in order, so that does
/// not happen to a view in memory.
/// </para>
/// <para>
/// Every method that changes the view takes the envelope of the event it applies, and refuses one
/// whose ID is not a revision (see <see cref="Revision.Parse"/>) at once, with a
/// <see cref="PermanentException"/> whose inner exception is a <see cref="NotARevisionException"/>,
/// and leaves the view as it is. So the mistake shows where it is made, rather than at the next
/// change of the same item.
/// </para>
/// <para>
/// An upcaster may split a stored event into several events, its parts, which all carry the ID of
/// the stored event (see <see cref="Envelope{TEvent}.Part"/>). Next to the revision of an item, the
/// view keeps the part of the last change, and for the same ID, a later part counts as newer than
/// an earlier one. So every part of a split event is applied, in order, even if several parts
/// change the same item, and applying the stored event again still changes nothing.
/// </para>
/// <para>
/// A change is a function that returns the changed item, such as <c>book =&gt; book with { Title =
/// title }</c>, and the view keeps what it returns. An item that a reader got before stays as it was,
/// unless the change writes into it, which a change of an item that cannot be copied with
/// <c>with</c> may do only if the view clones the item first (see <see cref="CloneWith"/>).
/// </para>
/// <para>
/// The view runs the functions it is given, such as a change, while it holds its lock. So these
/// functions must not call the view or one of its indexes, not even <see cref="GetAsync"/>, which
/// would wait for itself, and the view refuses such a call with an
/// <see cref="InvalidOperationException"/>. To use data of another item in a change, read it before.
/// </para>
/// <para>
/// This is the stored shape, not the answer to a query. Use the operators of LINQ to filter, order,
/// and project it into whatever an answer needs.
/// </para>
/// </remarks>
/// <typeparam name="TKey">The type of the keys.</typeparam>
/// <typeparam name="TItem">The type of the items.</typeparam>
public sealed class InMemoryView<TKey, TItem> : IKeyedView<TKey, TItem>, IRevisioned, IRevisionSink
    where TKey : notnull
    where TItem : class
{
    // One lock for reading and changing, rather than one that lets readers in together, since
    // reading takes no longer than copying references, and a lock that is not disposable keeps the
    // view from having to be disposed of. It also tells whether the current thread holds it, which
    // is how the view refuses a call from a function it runs.
    private readonly Lock _lock = new();

    private readonly Func<TItem, TKey> _keyOf;

    // The entries hold the items by key. The order keeps the keys in the order in which they were
    // inserted, and may still hold keys that have been deleted since. An entry knows its position
    // in the order, so that a key that was deleted and inserted again is only handed out at its
    // new position.
    private readonly Dictionary<TKey, Entry> _entries = [];

    private readonly List<TKey> _order = [];

    private readonly List<IInMemoryIndex<TKey, TItem>> _indexes = [];

    private Func<TItem, string, TItem>? _setRevision;

    private Func<TItem, TItem>? _clone;

    // The last event the view has seen, and what completes once it sees a newer one. Every waiter
    // waits for the same task, which the view completes and replaces on every newer event, so that
    // one event wakes them all. Its continuations run asynchronously, so that no waiter runs while
    // the view holds its lock.
    private string? _revision;

    private TaskCompletionSource _seenNewer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Creates an empty view, which takes the key of an item from the given function.
    /// </summary>
    /// <param name="keyOf">The function that returns the key of an item.</param>
    /// <exception cref="ArgumentNullException"><paramref name="keyOf"/> is null.</exception>
    public InMemoryView(Func<TItem, TKey> keyOf)
    {
        ArgumentNullException.ThrowIfNull(keyOf);

        _keyOf = keyOf;
    }

    /// <summary>
    /// Makes the view keep the revision of every item in the item itself, so that it travels with
    /// the item, for example to a caller that hands it over to a command later. The view sets it on
    /// every change, so changes do not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The revision of an item fits a precondition on the last event of a subject, such as
    /// <see cref="Precondition.OnEventId"/>, only if the item stands for exactly one subject, and the
    /// projection applies every event type of that subject to the item. Otherwise the two drift apart
    /// as soon as an event lands in the subject that the view does not apply to the item, and every
    /// command with the revision of the item fails with a conflict, until an event changes the item
    /// again. For an event type the item does not change for, call <see cref="Update"/> with a change
    /// that does nothing, which only moves the revision on. For an item that gathers several
    /// subjects, use <see cref="Precondition.OnStateRead"/> instead.
    /// </para>
    /// <para>
    /// Without it, the view keeps the revisions to itself. Set it up before the view is used.
    /// </para>
    /// </remarks>
    /// <param name="setRevision">The function that returns the item with the given revision, such as <c>(book, revision) =&gt; book with { Revision = revision }</c>.</param>
    /// <returns>The view, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="setRevision"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The view has a function to set the revision with already.</exception>
    public InMemoryView<TKey, TItem> RevisionIn(Func<TItem, string, TItem> setRevision)
    {
        ArgumentNullException.ThrowIfNull(setRevision);

        using (EnterLock())
        {
            if (_setRevision is not null)
            {
                throw new InvalidOperationException("The view sets the revision of its items with a function already.");
            }

            _setRevision = setRevision;
        }

        return this;
    }

    /// <summary>
    /// Makes the view hand every change of an existing item a clone of the item, rather than the
    /// item itself, so that a change may write into the item, for example into a list or a
    /// dictionary it holds, which a copy with <c>with</c> shares with the original.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The view hands out the items it keeps, and readers read them without its lock. A change that
    /// writes into an item without a clone reaches every reader of the item, while they read it. A
    /// change that replaces what it changes, such as <c>shelf =&gt; shelf with { BookIds = [..
    /// shelf.BookIds, id] }</c>, needs no clone.
    /// </para>
    /// <para>
    /// A new item has no readers yet, and a change that is skipped changes nothing, so neither is
    /// cloned. Set it up before the view is used.
    /// </para>
    /// </remarks>
    /// <param name="clone">The function that returns a clone of an item, which shares nothing with it that a change writes into.</param>
    /// <returns>The view, to go on with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="clone"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The view has a function to clone with already.</exception>
    public InMemoryView<TKey, TItem> CloneWith(Func<TItem, TItem> clone)
    {
        ArgumentNullException.ThrowIfNull(clone);

        using (EnterLock())
        {
            if (_clone is not null)
            {
                throw new InvalidOperationException("The view clones its items with a function already.");
            }

            _clone = clone;
        }

        return this;
    }

    /// <summary>
    /// Adds a secondary index to the view, which finds the items by the value the given function
    /// takes from them, such as the user they belong to. Several items may share a value, and the
    /// value of an item may be <see langword="null"/>, such as for a book that nobody has borrowed.
    /// The index is kept up to date with every change, also when the value of an item changes.
    /// </summary>
    /// <remarks>
    /// Add indexes before the view is used, since adding one reads every item.
    /// </remarks>
    /// <typeparam name="TValue">The type of the values.</typeparam>
    /// <param name="valueOf">The function that returns the value of an item.</param>
    /// <returns>The index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="valueOf"/> is null.</exception>
    public InMemoryIndex<TKey, TItem, TValue> Index<TValue>(Func<TItem, TValue> valueOf)
    {
        ArgumentNullException.ThrowIfNull(valueOf);

        using (EnterLock())
        {
            // The view only knows the index once it holds every item, so an item whose value fails
            // leaves the view without the index, rather than with one that misses items.
            var index = new InMemoryIndex<TKey, TItem, TValue>(this, valueOf);
            IInMemoryIndex<TKey, TItem> filing = index;
            foreach (var (key, entry) in EntriesInOrder())
            {
                filing.File(key, entry.Item)();
            }

            _indexes.Add(index);

            return index;
        }
    }

    /// <summary>
    /// Returns the last event the view has seen. The view keeps it in memory, so it ignores the
    /// token, and never fails.
    /// </summary>
    /// <param name="cancellationToken">The token to stop with, which the view ignores.</param>
    /// <returns>The ID of the last event the view has seen, or <see langword="null"/> while it has seen none.</returns>
    public Task<string?> GetRevisionAsync(CancellationToken cancellationToken = default)
    {
        using (EnterLock())
        {
            return Task.FromResult(_revision);
        }
    }

    /// <summary>
    /// Records an event as processed. An event the view has passed already does not move the
    /// revision backwards, which is what makes it safe to apply the same event twice after a
    /// restart. An ID that is not a revision cannot be compared, so the view ignores it.
    /// </summary>
    /// <param name="eventId">The ID of the event.</param>
    /// <exception cref="ArgumentNullException"><paramref name="eventId"/> is null.</exception>
    public void Seen(string eventId)
    {
        ArgumentNullException.ThrowIfNull(eventId);

        if (!ArchitectureKit.Revision.TryParse(eventId, out _))
        {
            return;
        }

        TaskCompletionSource seenNewer;
        using (EnterLock())
        {
            if (ArchitectureKit.Revision.Compare(eventId, _revision) <= 0)
            {
                return;
            }

            _revision = eventId;
            seenNewer = _seenNewer;
            _seenNewer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        seenNewer.SetResult();
    }

    /// <summary>
    /// Completes once the view has reached the given revision, at once if it has already.
    /// </summary>
    /// <param name="revision">The revision to wait for, or <see langword="null"/> for none, which every view has reached.</param>
    /// <param name="cancellationToken">The token to stop waiting with.</param>
    /// <returns>A task that completes once the view has reached the revision.</returns>
    /// <exception cref="NotARevisionException"><paramref name="revision"/> is not a revision.</exception>
    /// <exception cref="OperationCanceledException">The token was canceled before the view reached the revision.</exception>
    public Task WaitForAsync(string? revision, CancellationToken cancellationToken = default)
    {
        if (revision is null)
        {
            return Task.CompletedTask;
        }

        ArchitectureKit.Revision.Parse(revision);

        // The first look runs before anything is awaited, so that a call from a function the view
        // runs is refused at once, as every other call is, rather than with the task.
        return HasReached(revision, out var seenNewer) ? Task.CompletedTask : WaitForAsync(revision, seenNewer, cancellationToken);
    }

    /// <summary>
    /// Returns the item with the given key. The view keeps it in memory, so it ignores the token.
    /// </summary>
    /// <param name="key">The key of the item.</param>
    /// <param name="cancellationToken">The token to stop with, which the view ignores.</param>
    /// <returns>The item, or <see langword="null"/> if there is none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="key"/> is null.</exception>
    public Task<TItem?> GetAsync(TKey key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(key);

        using (EnterLock())
        {
            return Task.FromResult(_entries.TryGetValue(key, out var entry) ? entry.Item : null);
        }
    }

    /// <summary>
    /// Hands out every item, in the order in which they were inserted. The items are taken when
    /// the method is called, so a query can take its time without holding up the projection that
    /// feeds the view, and the sequence hands out the same items however often it is read. The view
    /// keeps them in memory, so it ignores the token.
    /// </summary>
    /// <param name="cancellationToken">The token to stop with, which the view ignores.</param>
    /// <returns>The items.</returns>
    public IAsyncEnumerable<TItem> AllAsync(CancellationToken cancellationToken = default)
    {
        using (EnterLock())
        {
            return ItemsInOrder().ToArray().ToAsyncEnumerable();
        }
    }

    /// <summary>
    /// Adds an item for the given event.
    /// </summary>
    /// <remarks>
    /// An item with the same key that has seen the event already, or a newer one, makes the view skip
    /// the event. If the event is newer than that item, a second item with the same key points to a
    /// mistake in the events or in the key. To add an item or change an existing one, use
    /// <see cref="Upsert"/>.
    /// </remarks>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="item">The item.</param>
    /// <returns><see cref="Outcome.Added"/> if the view added the item, and <see cref="Outcome.AlreadyApplied"/> if it skipped the event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/> or <paramref name="item"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision, or the key of the item is taken by an item that is older than the event.</exception>
    public Outcome Insert<TEvent>(Envelope<TEvent> envelope, TItem item)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(item);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            var key = _keyOf(item);

            if (_entries.TryGetValue(key, out var entry))
            {
                if (!applied.IsNewerThan(entry))
                {
                    return Outcome.AlreadyApplied;
                }

                throw new PermanentException($"The event {Quoted.Of(applied.Id)} inserts an item with the key {QuotedKey(key)}, which is already taken.");
            }

            Add(key, item, applied);

            return Outcome.Added;
        }
    }

    /// <summary>
    /// Changes the item with the given key, or adds one if there is none. The change gets the
    /// existing item, or <see langword="null"/>, so a single function describes both, and it has to
    /// return an item with the given key.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="key">The key of the item.</param>
    /// <param name="change">The function that returns the changed item, or the new one.</param>
    /// <returns><see cref="Outcome.Added"/> if the view added the item, <see cref="Outcome.Applied"/> if it changed the existing one, and <see cref="Outcome.AlreadyApplied"/> if the existing one has seen the event already, or a newer one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/>, <paramref name="key"/>, or <paramref name="change"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision, the change returns null, or it returns an item with another key.</exception>
    public Outcome Upsert<TEvent>(Envelope<TEvent> envelope, TKey key, Func<TItem?, TItem> change)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(change);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            if (_entries.ContainsKey(key))
            {
                return Change(key, applied, change);
            }

            var item = change(null) ?? throw ChangeReturnedNull(applied);

            var itemKey = _keyOf(item);
            if (!EqualityComparer<TKey>.Default.Equals(itemKey, key))
            {
                throw new PermanentException($"The event {Quoted.Of(applied.Id)} upserts an item with the key {QuotedKey(itemKey)} under the key {QuotedKey(key)}.");
            }

            Add(key, item, applied);

            return Outcome.Added;
        }
    }

    /// <summary>
    /// Changes the item with the given key. A change that returns the item as it is still moves its
    /// revision on.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="key">The key of the item.</param>
    /// <param name="change">The function that returns the changed item.</param>
    /// <returns><see cref="Outcome.Applied"/> if the view changed the item, <see cref="Outcome.Missing"/> if there is no such item, and <see cref="Outcome.AlreadyApplied"/> if it has seen the event already, or a newer one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/>, <paramref name="key"/>, or <paramref name="change"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision, the change returns null, or it changes the key of the item.</exception>
    public Outcome Update<TEvent>(Envelope<TEvent> envelope, TKey key, Func<TItem, TItem> change)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(change);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return Change(key, applied, change);
        }
    }

    /// <summary>
    /// Removes the item with the given key. Its revision goes with it, so an older event that adds
    /// the item again, such as one that is applied a second time, adds it again.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="key">The key of the item.</param>
    /// <returns><see cref="Outcome.Applied"/> if the view removed the item, <see cref="Outcome.Missing"/> if there is no such item, and <see cref="Outcome.AlreadyApplied"/> if it has seen the event already, or a newer one.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/> or <paramref name="key"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision.</exception>
    public Outcome Delete<TEvent>(Envelope<TEvent> envelope, TKey key)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(key);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return Remove(key, applied);
        }
    }

    /// <summary>
    /// Changes every matching item that has not seen the event yet. If changing one of them fails,
    /// the items that were changed before stay changed.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="match">The function that tells whether an item matches.</param>
    /// <param name="change">The function that returns the changed item.</param>
    /// <returns>How many items the view changed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/>, <paramref name="match"/>, or <paramref name="change"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision, the change returns null, or it changes the key of an item.</exception>
    public int UpdateWhere<TEvent>(Envelope<TEvent> envelope, Func<TItem, bool> match, Func<TItem, TItem> change)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(change);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return ChangeAll(KeysWhere(match), applied, change);
        }
    }

    /// <summary>
    /// Removes every matching item that has not seen the event yet.
    /// </summary>
    /// <typeparam name="TEvent">The type of the event.</typeparam>
    /// <param name="envelope">The envelope of the event.</param>
    /// <param name="match">The function that tells whether an item matches.</param>
    /// <returns>How many items the view removed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="envelope"/> or <paramref name="match"/> is null.</exception>
    /// <exception cref="PermanentException">The ID of the event is not a revision.</exception>
    public int DeleteWhere<TEvent>(Envelope<TEvent> envelope, Func<TItem, bool> match)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(match);

        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return RemoveAll(KeysWhere(match), applied);
        }
    }

    // The following methods let an index read and change the items it finds. It hands over how to
    // find their keys, since it may only look them up once the view holds its lock.
    internal IAsyncEnumerable<TItem> ItemsWith(Func<IEnumerable<TKey>> keysOf)
    {
        using (EnterLock())
        {
            return InOrder(keysOf()).Select(key => _entries[key].Item).ToArray().ToAsyncEnumerable();
        }
    }

    internal int UpdateWith<TEvent>(Envelope<TEvent> envelope, Func<IEnumerable<TKey>> keysOf, Func<TItem, TItem> change)
    {
        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return ChangeAll(InOrder(keysOf()), applied, change);
        }
    }

    internal int DeleteWith<TEvent>(Envelope<TEvent> envelope, Func<IEnumerable<TKey>> keysOf)
    {
        var applied = AppliedEvent.Of(envelope);

        using (EnterLock())
        {
            return RemoveAll(InOrder(keysOf()), applied);
        }
    }

    // Tells whether the view has reached the revision, and if not, hands out what completes once it
    // sees a newer event.
    private bool HasReached(string revision, out Task seenNewer)
    {
        using (EnterLock())
        {
            seenNewer = _seenNewer.Task;

            return ArchitectureKit.Revision.Compare(_revision, revision) >= 0;
        }
    }

    private async Task WaitForAsync(string revision, Task seenNewer, CancellationToken cancellationToken)
    {
        do
        {
            await seenNewer.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        while (!HasReached(revision, out seenNewer));
    }

    private static PermanentException ChangeReturnedNull(AppliedEvent applied) => new($"The change of the event {Quoted.Of(applied.Id)} returned null.");

    // A key comes from the data of an event, so it is quoted as every text from outside is, and it
    // is written invariantly, so that a message reads the same on every machine, whatever its
    // culture, as a decimal key would otherwise have a comma in German.
    private static string QuotedKey(TKey key) => Quoted.Of(string.Create(CultureInfo.InvariantCulture, $"{key}"));

    // Takes the lock, unless the current thread holds it already, which means that a function the
    // view runs calls the view, which would wait for itself.
    private Lock.Scope EnterLock()
    {
        if (_lock.IsHeldByCurrentThread)
        {
            throw new InvalidOperationException(
                "A function that the view runs calls the view or one of its indexes, which would wait for itself, so read what the function needs beforehand.");
        }

        return _lock.EnterScope();
    }

    // The following methods expect the lock to be held.
    private IEnumerable<KeyValuePair<TKey, Entry>> EntriesInOrder()
    {
        for (var position = 0; position < _order.Count; position++)
        {
            var key = _order[position];
            if (_entries.TryGetValue(key, out var entry) && entry.Position == position)
            {
                yield return new(key, entry);
            }
        }
    }

    private IEnumerable<TItem> ItemsInOrder() => EntriesInOrder().Select(pair => pair.Value.Item);

    private List<TKey> KeysWhere(Func<TItem, bool> match) =>
        [.. EntriesInOrder().Where(pair => match(pair.Value.Item)).Select(pair => pair.Key)];

    // Copies the keys, since changing the items changes the index that handed them over.
    private List<TKey> InOrder(IEnumerable<TKey> keys) => [.. keys.OrderBy(key => _entries[key].Position)];

    // Takes the value of the item for every index, before anything changes.
    private List<Action> FilingsOf(TKey key, TItem item) => [.. _indexes.Select(index => index.File(key, item))];

    private TItem WithRevision(TItem item, AppliedEvent applied) =>
        _setRevision is null
            ? item
            : _setRevision(item, applied.Id) ?? throw new PermanentException("The function that sets the revision of an item returned null.");

    private void Add(TKey key, TItem item, AppliedEvent applied)
    {
        var stored = WithRevision(item, applied);
        var filings = FilingsOf(key, stored);

        _entries[key] = new Entry(stored, applied, _order.Count);
        _order.Add(key);

        foreach (var file in filings)
        {
            file();
        }
    }

    // Applies a change to one item, if the event is newer than the item. Everything that may fail
    // runs before the entry changes, so that a failure leaves the item as it was.
    private Outcome Change(TKey key, AppliedEvent applied, Func<TItem, TItem> change)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return Outcome.Missing;
        }

        if (!applied.IsNewerThan(entry))
        {
            return Outcome.AlreadyApplied;
        }

        var original = _clone is null
            ? entry.Item
            : _clone(entry.Item) ?? throw new PermanentException("The function that clones an item returned null.");

        var changed = change(original) ?? throw ChangeReturnedNull(applied);

        var changedKey = _keyOf(changed);
        if (!EqualityComparer<TKey>.Default.Equals(changedKey, key))
        {
            throw new PermanentException($"The event {Quoted.Of(applied.Id)} changes the key of an item from {QuotedKey(key)} to {QuotedKey(changedKey)}.");
        }

        var stored = WithRevision(changed, applied);
        var filings = FilingsOf(key, stored);

        entry.Change(stored, applied);

        foreach (var file in filings)
        {
            file();
        }

        return Outcome.Applied;
    }

    private int ChangeAll(List<TKey> keys, AppliedEvent applied, Func<TItem, TItem> change)
    {
        var changed = 0;
        foreach (var key in keys)
        {
            if (Change(key, applied, change) == Outcome.Applied)
            {
                changed++;
            }
        }

        return changed;
    }

    private Outcome Remove(TKey key, AppliedEvent applied)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return Outcome.Missing;
        }

        if (!applied.IsNewerThan(entry))
        {
            return Outcome.AlreadyApplied;
        }

        foreach (var index in _indexes)
        {
            index.Remove(key);
        }

        _entries.Remove(key);
        Compact();

        return Outcome.Applied;
    }

    private int RemoveAll(List<TKey> keys, AppliedEvent applied)
    {
        var removed = 0;
        foreach (var key in keys)
        {
            if (Remove(key, applied) == Outcome.Applied)
            {
                removed++;
            }
        }

        return removed;
    }

    // Drops the keys of removed items from the order once they make up most of it, so that removing
    // stays cheap, and the order does not grow without bounds.
    private void Compact()
    {
        if (_order.Count < (2 * _entries.Count) + 16)
        {
            return;
        }

        var kept = EntriesInOrder().ToList();

        _order.Clear();
        foreach (var (key, entry) in kept)
        {
            entry.Position = _order.Count;
            _order.Add(key);
        }
    }

    // An item together with the event that changed it last, and where its key is in the order.
    private sealed class Entry(TItem item, AppliedEvent applied, int position)
    {
        public TItem Item { get; private set; } = item;

        public ulong Revision { get; private set; } = applied.Number;

        public int Part { get; private set; } = applied.Part;

        public int Position { get; set; } = position;

        public void Change(TItem item, AppliedEvent applied)
        {
            Item = item;
            Revision = applied.Number;
            Part = applied.Part;
        }
    }

    // The event a change of the view applies: its ID, which becomes the revision of the item, the
    // same ID read as a number, which is what the view compares, and its part.
    private readonly record struct AppliedEvent(string Id, ulong Number, int Part)
    {
        // Refuses an ID that is not a revision, so that the view never keeps an ID it cannot
        // compare with the next one, and fails where the mistake is made. That includes the empty
        // ID, which would come before every revision, so that every change with it would be
        // skipped silently.
        public static AppliedEvent Of<TEvent>(Envelope<TEvent> envelope)
        {
            if (!ArchitectureKit.Revision.TryParse(envelope.Id, out var number))
            {
                throw new PermanentException(
                    $"An operation on a view needs the ID of the event it applies, not {Quoted.Of(envelope.Id)}.",
                    new NotARevisionException(envelope.Id));
            }

            return new AppliedEvent(envelope.Id, number, envelope.Part);
        }

        // An event with a higher ID is newer, whatever its part, and for the same ID, a later part
        // is newer than an earlier one.
        public bool IsNewerThan(Entry entry) =>
            Number == entry.Revision ? Part > entry.Part : Number > entry.Revision;
    }
}
