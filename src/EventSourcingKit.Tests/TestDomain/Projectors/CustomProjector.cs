using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Projecting;

namespace EventSourcingKit.Tests.TestDomain.Projectors;

public class CustomProjector : IProjector
{
    private readonly IList<EventMetadata> _eventMetadata = [];

    public IList<EventMetadata> EventMetadata => _eventMetadata.AsReadOnly();

    public Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData
    {
        _eventMetadata.Add(@event);

        return Task.CompletedTask;
    }
}
