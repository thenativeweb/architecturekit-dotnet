using EventSourcingDb.Types;
using MediatR;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;
using Pulse.Store;
using BookRegisteredEventV1 = Pulse.Examples.RestMediatrEntityFramework.Application.Books.Events.BookRegisteredEventV1;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Books.CommandHandlers;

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
            [Precondition.IsSubjectPristinePrecondition(subject)],
            cancellationToken
        );

        return bookId;
    }
}

