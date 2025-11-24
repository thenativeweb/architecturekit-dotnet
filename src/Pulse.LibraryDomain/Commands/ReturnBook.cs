namespace Pulse.LibraryDomain.Commands;

public record ReturnBookCommand(
        Guid BookId,
        Guid UserId
);
