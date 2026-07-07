using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Api.Books.Dtos;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.ReadModel.Projections.Catalog;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;
using EventSourcingKit.Examples.RestMediatrPostgres.Infrastructure;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Api.Books;

[ApiController]
[Route("/books")]
public class BookController(
    IMediator mediator,
    IProjectionRepository<Book, Guid> projectionRepository
) : ControllerBase
{
    [HttpGet("{id}")]
    public async Task<BookDto> GetBook(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var book = await projectionRepository.GetById(id, cancellationToken);

        return book.ToDto();
    }

    [HttpGet]
    public async Task<IEnumerable<BookDto>> GetBooks(
        CancellationToken cancellationToken
    )
    {
        var books = await projectionRepository.GetAll(cancellationToken);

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

    [HttpPost("checkout")]
    public async Task CheckOutBook(
        [FromBody] CheckOutBookCommand checkOutBookCommand,
        CancellationToken cancellationToken
    )
    {
        await mediator.Send(checkOutBookCommand, cancellationToken);
    }
}

