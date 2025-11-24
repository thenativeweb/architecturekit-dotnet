using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-registered.v1")]
public record BookRegisteredEventV1(
    Guid BookId,
    string Title,
    string Author
) : IEventData;
