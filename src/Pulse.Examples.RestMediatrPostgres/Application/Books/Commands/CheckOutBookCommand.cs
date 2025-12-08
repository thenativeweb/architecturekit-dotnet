using MediatR;

namespace Pulse.Examples.RestMediatrPostgres.Application.Books.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
) : IRequest;

