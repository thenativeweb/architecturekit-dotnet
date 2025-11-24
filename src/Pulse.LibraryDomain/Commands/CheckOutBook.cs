namespace Pulse.LibraryDomain.Commands;

public record CheckOutBookCommand(
        Guid BookId,
        Guid UserId
);
