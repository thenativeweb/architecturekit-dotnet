namespace Pulse.LibraryDomain.Commands;

public record RegisterBookCommand(
        string Title,
        string Author
);
