using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Pulse.LibraryDomain.Commands;

public record ReserveBookCommand(
    Guid BookId,
    Guid UserId
);
