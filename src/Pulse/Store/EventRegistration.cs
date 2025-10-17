using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Pulse.Store;

public class EventRegistration(
  IEventDiscovery eventDiscovery,
  IEventStore eventStore,
  IOptions<JsonSerializerOptions> jsonSerializerOptions
) : IEventRegistration
{
  public async Task RegisterDomainEvents(CancellationToken cancellationToken)
  {
    foreach (var evnt in eventDiscovery.EventTypes)
    {
      // await eventStore.RegisterEventSchema(evnt.Key, )
      
    }
    
  }
}
