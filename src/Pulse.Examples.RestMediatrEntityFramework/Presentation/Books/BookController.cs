using MediatR;
using Microsoft.AspNetCore.Mvc;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Projections;
using Pulse.Examples.RestMediatrEntityFramework.Infrastructure;
using Pulse.Examples.RestMediatrEntityFramework.Presentation.Books.Dtos;

namespace Pulse.Examples.RestMediatrEntityFramework.Presentation.Books;

[ApiController]
[Route("/books")]
public class BookController(
    IMediator mediator,
    ICollectionProjectionRepository<Book, Guid> collectionProjectionRepository
) : ControllerBase
{
    [HttpGet("{id}")]
    public async Task<BookDto> GetBook(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var book = await collectionProjectionRepository.GetById(id, cancellationToken);

        return book.ToDto();
    }

    [HttpGet]
    public async Task<IEnumerable<BookDto>> GetBooks(
        CancellationToken cancellationToken
    )
    {
        var books = await collectionProjectionRepository.GetAll(cancellationToken);

        return books.Select(b => b.ToDto());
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

