using EventSourcingDb.Types;
using Pulse.LibraryDomain.Commands;
using Pulse.LibraryDomain.Events;
using Pulse.LibraryDomain.Models;
using Pulse.Replaying;
using Pulse.Store;

namespace Pulse.LibraryDomain.CommandHandlers;

public class ReserveBookCommandHandler(
        IEventStore eventStore,
        IReplayService<Book> replayService
)
{
        public async Task Handle(
            ReserveBookCommand command,
            CancellationToken cancellationToken
        )
        {
            var subject = new Subject($"/books/{command.BookId}");
            var book = await replayService.GetCurrentState(subject, cancellationToken);

            if (book.State is not BookState.Available)
            {
                throw new InvalidOperationException("Book is not available for reservation.");
            }

            var bookReservedEvent = new BookReservedEventV1(
                command.BookId,
                command.UserId
            );
            var bookReservedEventCandidate = new EventCandidate(
                subject,
                bookReservedEvent
            );

            await eventStore.StoreEvents(
                [bookReservedEventCandidate],
                [Precondition.IsSubjectPopulatedPrecondition(subject)],
                cancellationToken
            );
        }
}
