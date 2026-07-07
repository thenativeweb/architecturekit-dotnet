using System;
using System.Threading.Tasks;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Events;
using EventSourcingKit.Store;
using MassTransit;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.WriteModel.Book.Commands;

public record RegisterBookCommand(
    string Title,
    string Author
);

public record RegisterBookCommandResult(
    Guid BookId
);

public class RegisterBookCommandHandler(
    IEventStore eventStore
) : IConsumer<RegisterBookCommand>
{
    public async Task Consume(ConsumeContext<RegisterBookCommand> context)
    {
        var command = context.Message;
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
            context.CancellationToken
        );

        await context.RespondAsync(new RegisterBookCommandResult(bookId));
    }
}
