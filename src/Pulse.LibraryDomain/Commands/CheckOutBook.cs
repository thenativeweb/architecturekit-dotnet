using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Pulse.LibraryDomain.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
);
