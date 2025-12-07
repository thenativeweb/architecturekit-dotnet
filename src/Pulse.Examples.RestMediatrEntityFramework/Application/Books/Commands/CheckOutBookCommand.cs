using MediatR;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
) : IRequest;

