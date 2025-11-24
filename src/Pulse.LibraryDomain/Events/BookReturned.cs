using Pulse.Annotations;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-returned.v1")]
public record BookReturnedEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;
