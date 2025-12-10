using EventSourcingDb.Types;
using MassTransit;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Commands;
using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Events;
using Pulse.Store;

namespace Pulse.Examples.GraphQlMassTransitMongo.Application.Books.CommandHandlers;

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
            [Precondition.IsSubjectPristinePrecondition(subject)],
            context.CancellationToken
        );

        await context.RespondAsync(new RegisterBookCommandResult(bookId));
    }
}
