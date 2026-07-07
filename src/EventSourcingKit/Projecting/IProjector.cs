using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Projecting;

public interface IProjector
{
    public Task Project<TEvent>(
        Event<TEvent> @event,
        CancellationToken cancellationToken
    ) where TEvent : class, IEventData;
}
