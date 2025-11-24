using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Pulse.Annotations;

namespace Pulse.LibraryDomain.Events;

[EventType("de.pulse.tests.book-checked-out.v1")]
public record BookCheckedOutEventV1(
    Guid BookId,
    Guid UserId
) : IEventData;
