using MediatR;
using Pulse.Annotations;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Events;

[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
  Guid BookId,
  string Title,
  string Author
) : INotification, IEventData;
