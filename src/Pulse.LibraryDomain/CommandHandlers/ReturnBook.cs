using EventSourcingDb.Types;
using Pulse.LibraryDomain.Commands;
using Pulse.LibraryDomain.Events;
using Pulse.LibraryDomain.Models;
using Pulse.Replaying;
using Pulse.Store;

namespace Pulse.LibraryDomain.CommandHandlers;

public class ReturnBookCommandHandler(
        IEventStore eventStore,
        IReplayService<Book> replayService
)
{
        public async Task Handle(
            ReturnBookCommand command,
            CancellationToken cancellationToken
        )
        {
            var subject = new Subject($"/books/{command.BookId}");
            var book = await replayService.GetCurrentState(subject, cancellationToken);

            if (book.State is BookState.Available or BookState.Reserved)
            {
                throw new InvalidOperationException("This book should be in the library, please check the book id.");
            }

            var bookReturnedEvent = new BookReturnedEventV1(
                command.BookId,
                command.UserId
            );
            var bookReturnedEventCandidate = new EventCandidate(
                subject,
                bookReturnedEvent
            );

            await eventStore.StoreEvents(
                [bookReturnedEventCandidate],
                [Precondition.IsSubjectPopulatedPrecondition(subject)],
                cancellationToken
            );
        }
}
