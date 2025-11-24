using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb.Types;
using Pulse.LibraryDomain.Commands;
using Pulse.LibraryDomain.Events;
using Pulse.Store;

namespace Pulse.LibraryDomain.CommandHandlers;

public class RegisterBookCommandHandler(
    IEventStore eventStore
)
{
    public async Task Handle(
        RegisterBookCommand command,
        CancellationToken cancellationToken
    )
    {
        var bookRegisteredEvent = new BookRegisteredEventV1(
            Guid.CreateVersion7(),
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
    }
}
