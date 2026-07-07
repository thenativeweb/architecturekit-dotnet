using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using EventSourcingKit.Store;
using MediatR;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;

public record RegisterBookCommand(
    string Title,
    string Author
) : IRequest<Guid>;

public class RegisterBookCommandHandler(
    IEventStore eventStore
) : IRequestHandler<RegisterBookCommand, Guid>
{
    public async Task<Guid> Handle(
        RegisterBookCommand command,
        CancellationToken cancellationToken
    )
    {
        var bookId = Guid.CreateVersion7();
        var bookRegisteredEvent = new BookRegisteredEventV1(
            bookId,
            command.Title,
            command.Author
        );
        var subject = new Subject($"/books/{bookRegisteredEvent.BookId}");
        var bookRegisteredEventCandidate = new EventCandidate(
            subject,
            bookRegisteredEvent
        );

        await eventStore.StoreEvents(
            [bookRegisteredEventCandidate],
            [new IsSubjectPristinePrecondition(subject)],
            cancellationToken
        );

        return bookId;
    }
}
