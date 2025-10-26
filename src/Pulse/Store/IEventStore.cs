using System.Text.Json;
using EventSourcingDb.Types;

namespace Pulse.Store;

public interface IEventStore
{
  Task Ping(CancellationToken cancellationToken = default);

  Task VerifyApiToken(CancellationToken cancellationToken = default);

  Task<IReadOnlyCollection<Event>> StoreEvents(
    IEnumerable<EventCandidate> eventCandidates,
    IEnumerable<Precondition>? preconditions = null,
    CancellationToken cancellationToken = default
  );

  IAsyncEnumerable<Event> GetEvents(
    Subject subject,
    ReadEventsOptions? readEventsOptions = null,
    CancellationToken cancellationToken = default
  );

  IAsyncEnumerable<Event> ObserveEvents(
    Subject subject,
    ObserveEventsOptions? observeEventsOptions = null,
    CancellationToken cancellationToken = default
  );

  IAsyncEnumerable<T?> RunEventQlQuery<T>(
    string query,
    CancellationToken cancellationToken = default
  );

  Task RegisterEventSchema(
    string eventType,
    JsonElement schema,
    CancellationToken token = default
  );

  IAsyncEnumerable<Subject> GetSubjects(
    Subject baseSubject,
    CancellationToken token = default
  );

  IAsyncEnumerable<EventType> GetEventTypes(
    CancellationToken token = default
  );

  Task<EventType> GetEventType(
    string type,
    CancellationToken token = default
  );
}
