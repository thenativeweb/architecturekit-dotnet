using MediatR;

namespace Pulse.Examples.RestMediatrPostgres.Application.Books.Commands;

public record RegisterBookCommand(
    string Title,
    string Author
) : IRequest<Guid>;

