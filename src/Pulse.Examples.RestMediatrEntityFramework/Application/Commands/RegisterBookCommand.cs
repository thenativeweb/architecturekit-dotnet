using MediatR;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Commands;

public record RegisterBookCommand(
  string Title,
  string Author
) : IRequest<Guid>;
