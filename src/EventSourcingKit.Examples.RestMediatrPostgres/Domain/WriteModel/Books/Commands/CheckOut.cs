using System;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Events;
using EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.State;
using EventSourcingKit.Store;
using MediatR;

namespace EventSourcingKit.Examples.RestMediatrPostgres.Domain.WriteModel.Books.Commands;

public record CheckOutBookCommand(
    Guid BookId,
    Guid UserId
) : IRequest;

public class CheckOutBookCommandHandler(
    IEventStore eventStore
) : IRequestHandler<CheckOutBookCommand>
{
    public async Task Handle(
        CheckOutBookCommand command,
        CancellationToken cancellationToken
    )
    {
        var subject = new Subject($"/books/{command.BookId}");
        var bookState = await eventStore.ReplayToCurrentState<BookState, Guid>(subject, cancellationToken);

        switch (bookState.Status)
        {
            case BookStatus.CheckedOut:
                throw new InvalidOperationException("Book is already checked out.");
            case BookStatus.Reserved when bookState.UserId != command.UserId:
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
            [new IsSubjectPopulatedPrecondition(subject)],
            cancellationToken
        );
    }
}
