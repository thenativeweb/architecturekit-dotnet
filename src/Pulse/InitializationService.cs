using Microsoft.Extensions.Hosting;
using Pulse.Observing;
using Pulse.Projecting;

namespace Pulse;

public class InitializationService(
  IEventStoreObserver eventStoreObserver
  ) : BackgroundService
{
  protected override Task ExecuteAsync(CancellationToken cancellationToken)
  {
    return eventStoreObserver.Start(cancellationToken);
  }
}
