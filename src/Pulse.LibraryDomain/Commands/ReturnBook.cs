using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
namespace Pulse.LibraryDomain.Commands;

public record ReturnBookCommand(
    Guid BookId,
    Guid UserId
);
