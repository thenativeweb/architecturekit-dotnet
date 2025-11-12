using MediatR;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Commands;

public record CheckOutBookCommand(
  Guid BookId,
  Guid UserId
) : IRequest;
