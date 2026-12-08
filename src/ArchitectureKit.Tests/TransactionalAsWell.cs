using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;

namespace ArchitectureKit.Tests;

// Projections that are transactional as well, which everything that drives a projection outside of
// its transactions refuses. They do nothing, since none of them may get as far as applying an event.
internal static class TransactionalAsWell
{
    public sealed class Plain : IProjection, ITransactionalProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    public sealed class Resumable : IResumableProjection, ITransactionalProjection
    {
        public Task ApplyAsync(Event @event, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetCheckpointAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SaveCheckpointAsync(string eventId, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<ITransaction> BeginAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
