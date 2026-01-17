using EventSourcingDb.Types;
using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.State;
using Pulse.Store;

namespace Pulse.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
);


public class CheckOutBookCommandHandler(
    IEventStore eventStore
) : IConsumer<CheckOutBookCommand>
{
    public async Task Consume(ConsumeContext<CheckOutBookCommand> context)
    {
        var command = context.Message;

        var subject = new Subject($"/books/{command.BookId}");
        var book = await eventStore.GetCurrentState<BookState>(subject, context.CancellationToken);

        switch (book.Status)
        {
            case BookStatus.CheckedOut:
                throw new InvalidOperationException("Book is already checked out.");
            case BookStatus.Reserved when book.UserId != command.UserId:
                throw new InvalidOperationException("Book is reserved by another user and cannot be checked out.");
            case BookStatus.Lost:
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
            context.CancellationToken
        );
    }
}
