using MediatR;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;

public record RegisterBookCommand(
    string Title,
    string Author
) : IRequest<Guid>;

