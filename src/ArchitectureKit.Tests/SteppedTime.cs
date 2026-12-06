using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit.Tests;

// A clock that moves only when told to, and whose timers fire at once, moving the clock on by their
// due time, so that the delays of a projection run take no time in a test, and still count as
// time that has passed. A test moves the clock on by itself to let time pass elsewhere, such as
// while a stream is followed.
//
// Only as many timers fire as TimersToFire allows, if it is set, and every later one never fires,
// so that a run that waits to reconnect stays where it is, and a test can look at its status.
public sealed class SteppedTime(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _lock = new();

    private DateTimeOffset _now = start;

    private int _firedTimers;

    public SteppedTime()
        : this(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero))
    {
    }

    public int? TimersToFire { get; init; }

    // The timestamps count the ticks of the clock, so that the time a run measures with them moves
    // with the clock as well.
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public void Advance(TimeSpan by)
    {
        lock (_lock)
        {
            _now += by;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new FiringTimer();
        if (dueTime == Timeout.InfiniteTimeSpan || !TryFire())
        {
            return timer;
        }

        Advance(dueTime);

        // The timer fires on the thread pool, after it has been handed out, as a real timer does,
        // so that whoever created it is ready for it.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            if (!timer.IsDisposed)
            {
                callback(state);
            }
        });

        return timer;
    }

    private bool TryFire()
    {
        lock (_lock)
        {
            if (_firedTimers >= TimersToFire)
            {
                return false;
            }

            _firedTimers++;

            return true;
        }
    }

    private sealed class FiringTimer : ITimer
    {
        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period) => !IsDisposed;

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }
    }
}
