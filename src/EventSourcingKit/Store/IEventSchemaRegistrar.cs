using System.Threading;
using System.Threading.Tasks;
namespace EventSourcingKit.Store;

internal interface IEventSchemaRegistrar
{
    public Task RegisterEventSchemasIfApplicable(CancellationToken cancellationToken);
}

