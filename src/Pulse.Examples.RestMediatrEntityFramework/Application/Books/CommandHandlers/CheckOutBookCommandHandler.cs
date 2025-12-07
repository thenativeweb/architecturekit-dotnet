using EventSourcingDb.Types;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Commands;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Events;
using Pulse.Examples.RestMediatrEntityFramework.Application.Books.Models;
using Pulse.Replaying;
using Pulse.Store;

namespace Pulse.Examples.RestMediatrEntityFramework.Application.Books.CommandHandlers;

public class CheckOutBookCommandHandler(
    IEventStore eventStore,
    IReplayService<Book> replayService
)
{
    public async Task Handle(
        CheckOutBookCommand command,
        CancellationToken cancellationToken
    )
    {
        var subject = new Subject($"/books/{command.BookId}");
        var book = await replayService.GetCurrentState(subject, cancellationToken);

        switch (book.State)
        {
            case BookState.CheckedOut:
                throw new InvalidOperationException("Book is already checked out.");
            case BookState.Reserved when book.UserId != command.UserId:
                throw new InvalidOperationException("Book is reserved by another user and cannot be checked out.");
            case BookState.Lost:
                throw new InvalidOperationException("Book is not available.");
        }

        var checkedOutEvent = new BookCheckedOutEventV1(
            command.BookId,
            command.UserId
        );
        var bookCheckedOutEventCandidate = new EventCandidate(
            subject,
            checkedOutEvent
        );

        await eventStore.StoreEvents(
            [bookCheckedOutEventCandidate],
            [Precondition.IsSubjectPopulatedPrecondition(subject)],
            cancellationToken
        );
    }
}

