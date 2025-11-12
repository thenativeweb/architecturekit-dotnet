using MediatR;
using Microsoft.AspNetCore.Mvc;
using Pulse.Examples.RestMediatrEntityFramework.Application.Commands;
using Pulse.Examples.RestMediatrEntityFramework.Application.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

namespace Pulse.Examples.RestMediatrEntityFramework.Presentation;

[ApiController]
[Route("/books")]
public class BookController(
  IMediator mediator,
  BookRepository bookRepository
) : ControllerBase
{
  [HttpGet("{id}")]
  public async Task<Book> GetBook(Guid id)
  {
    return await bookRepository.GetById(id);
  }

  [HttpPost("register")]
  public async Task<Guid> RegisterBook(
    [FromBody] RegisterBookCommand registerBookCommand
  )
  {
    return await mediator.Send(registerBookCommand);
  }
}
