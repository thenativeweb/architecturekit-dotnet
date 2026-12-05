using System;
using System.Threading;
using System.Threading.Tasks;

namespace ArchitectureKit.Testing;

// Starts something once per process, for every caller, such as the database that the tests share.
//
// The start runs on its own, apart from the callers, so that a caller that stops waiting, for
// example since its test timed out, does not stop it, and the callers after it get what was
// started. A failed start is not tried again: the task keeps the failure, so every caller fails
// with the same exception, rather than waiting for another start that would most likely fail as
// well.
internal sealed class StartedOnce<T>(Func<Task<T>> start)
{
    private readonly Lazy<Task<T>> _started = new(() => Task.Run(start), LazyThreadSafetyMode.ExecutionAndPublication);

    public Task<T> GetAsync(CancellationToken cancellationToken) => _started.Value.WaitAsync(cancellationToken);
}
