using MediatR;
using Microsoft.AspNetCore.Mvc;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;

namespace Pulse.Examples.RestMediatrEntityFramework.Presentation;

[ApiController]
[Route("/books")]
public class BookController(
  IMediator mediator,
  ICollectionProjectionRepository<Book, Guid> collectionProjectionRepository
) : ControllerBase
{
  [HttpGet("{id}")]
  public async Task<Book> GetBook(
    Guid id,
    CancellationToken cancellationToken
  )
  {
    return await collectionProjectionRepository.GetById(id, cancellationToken);
  }

  [HttpGet]
  public async Task<IEnumerable<Book>> GetBooks(
    CancellationToken cancellationToken
  )
  {
    return await collectionProjectionRepository.GetAll(cancellationToken);
  }

  [HttpPost("register")]
  public async Task<Guid> RegisterBook(
    [FromBody] RegisterBookCommand registerBookCommand,
    CancellationToken cancellationToken
  )
  {
    return await mediator.Send(registerBookCommand, cancellationToken);
  }
}
