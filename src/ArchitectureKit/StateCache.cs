using System;
using System.Collections.Generic;
using System.Threading;

namespace ArchitectureKit;

// A state the cache holds, together with how it is built and the ID of the last event it was
// built from.
internal readonly record struct CachedState<TState>(StateShape Shape, TState State, string LastEventId);

// Holds the states of the most recently used subjects, together with the ID of the last event each
// of them was built from. Only what was read is cached, never what a command has written: without a
// precondition, someone else may have written in between, and reading from the last read event
// onwards picks that up, as well as the events of the command itself.
//
// Besides the subject, the type of the state is part of the key, because two states can be built
// from the same subject, and each of them folds the events into something else. It is the type
// rather than the State, since an application may build a new State for every command, for example
// in a method that returns it. Every entry holds its state in a holder of the type of its key, so
// that the state comes back with its type, even if it is null.
//
// The cache never changes a state it holds, it only replaces it, so a state that it hands out may be
// copied outside of the lock.
internal sealed class StateCache(int maxSubjects)
{
    private readonly Lock _lock = new();

    private readonly Dictionary<(Type StateType, string Subject), LinkedListNode<Entry>> _entries = [];

    // Holds the entries from the most to the least recently used one, so that the last one is the
    // one to evict.
    private readonly LinkedList<Entry> _order = [];

    public bool TryGet<TState>(string subject, out CachedState<TState> cached)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue((typeof(TState), subject), out var node))
            {
                cached = default;
                return false;
            }

            _order.Remove(node);
            _order.AddFirst(node);

            var holder = (Holder<TState>)node.Value.State;
            cached = new CachedState<TState>(node.Value.Shape, holder.State, node.Value.LastEventId);
            return true;
        }
    }

    // Caches a state, unless a state built from a later event is cached already. Two commands on
    // the same subject may finish in any order, and the one that read less must not replace the one
    // that read more.
    //
    // A state of another shape does not replace the cached one either. It is a different state of
    // the same type, which TryGet reports the next time.
    public void Put<TState>(string subject, StateShape shape, TState state, string lastEventId)
    {
        var key = (typeof(TState), subject);

        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var node))
            {
                var entry = node.Value;
                if (!entry.Shape.IsAlike(shape))
                {
                    return;
                }

                if (IsAtLeast(lastEventId, entry.LastEventId))
                {
                    entry.State = new Holder<TState>(state);
                    entry.LastEventId = lastEventId;
                }

                _order.Remove(node);
                _order.AddFirst(node);
                return;
            }

            _entries.Add(key, _order.AddFirst(new Entry(key, shape, new Holder<TState>(state), lastEventId)));

            if (_order.Count > maxSubjects && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _entries.Remove(oldest.Value.Key);
            }
        }
    }

    // The IDs come from the database, so they are revisions, but an ID that is not one does not
    // replace anything, rather than failing a read that has succeeded.
    private static bool IsAtLeast(string eventId, string otherEventId) =>
        Revision.TryParse(eventId, out var revision) && Revision.TryParse(otherEventId, out var otherRevision) && revision >= otherRevision;

    private sealed class Entry((Type StateType, string Subject) key, StateShape shape, object state, string lastEventId)
    {
        public (Type StateType, string Subject) Key { get; } = key;

        public StateShape Shape { get; } = shape;

        // The holder of the state, of the type of the key.
        public object State { get; set; } = state;

        public string LastEventId { get; set; } = lastEventId;
    }

    private sealed class Holder<TState>(TState state)
    {
        public TState State { get; } = state;
    }
}
