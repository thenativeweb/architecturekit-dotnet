namespace Pulse.LibraryDomain.Commands;

public record ReserveBookCommand(
        Guid BookId,
        Guid UserId
);
