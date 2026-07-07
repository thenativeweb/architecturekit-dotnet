using System;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Api.Books.Dtos;

public record BookDto(
    Guid Id,
    string Title,
    string Author,
    BookStatus Status
);

