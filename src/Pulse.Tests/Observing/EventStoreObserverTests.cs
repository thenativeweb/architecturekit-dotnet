using System.Runtime.CompilerServices;
using EventSourcingDb.Types;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Pulse.Defaults;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Store;
using Pulse.Tests.TestDomain.Events;
using Pulse.Tests.TestSetup;
using Pulse.Utils;
using Xunit;

namespace Pulse.Tests.Observing;

public class EventStoreObserverTests(
    ITestOutputHelper testOutputHelper
)
{
    [Fact]
    public async Task ObserverSetsException()
    {
        var logger = new TestOutputLogger<EventStoreObserver>(testOutputHelper);

        var eventStoreMock = new Mock<IEventStore>();
        eventStoreMock
            .SetupSequence(s => s.ObserveEvents(
                    It.IsAny<Subject>(),
                    It.IsAny<ObserveEventsOptions>(),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(1, 3, TestContext.Current.CancellationToken))
            .Returns(GenerateTestEvents(2, 3, TestContext.Current.CancellationToken));

        var projectorMock = new Mock<IProjector>();
        var exception = new Exception("Projection failed");
        projectorMock
            .SetupSequence(p => p.Project(It.IsAny<Event<BookRegisteredEventV1>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.Delay(2000, TestContext.Current.CancellationToken)) // Successfully process event 1 with simulated delay
            .ThrowsAsync(exception) // Fail on event 2
            .Returns(Task.CompletedTask) // Successfully process event 2 on retry
            .Returns(Task.CompletedTask); // Successfully process event 3

        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(eventStoreMock.Object);
        serviceCollection.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        serviceCollection.AddScoped(_ => projectorMock.Object);

        var serviceProvider = serviceCollection.BuildServiceProvider();

        var observer = new EventStoreObserver(
            logger,
            serviceProvider
        );

        observer.States.Last().Should().BeOfType<NotStartedYetState>();
        await observer.Start(TestContext.Current.CancellationToken);

        await Task.Delay(1000, TestContext.Current.CancellationToken);
        observer.States.Last().Should().BeOfType<ObservingState>();

        var observeFirstCompletion = async () => await observer.Completion;
        await observeFirstCompletion.Should().ThrowAsync<Exception>();

        var checkpointStore = serviceProvider.GetRequiredService<ICheckpointStore>();
        var lastCheckpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        lastCheckpoint.EventId.Should().Be(1);

        observer.States.Last().Should().BeOfType<FailedState>();
        observer.States.Last().As<FailedState>().Exception.Should().Be(exception);

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 1),
                It.IsAny<CancellationToken>()
            ),
            Times.Once
        );

        await observer.Start(TestContext.Current.CancellationToken);

        var observeSecondCompletion = async () => await observer.Completion;
        await observeSecondCompletion.Should().NotThrowAsync();

        observer.States.Last().Should().BeOfType<CompletedState>();
        lastCheckpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        lastCheckpoint.EventId.Should().Be(3);

        projectorMock.Verify(
            p => p.Project(
                It.IsAny<Event<BookRegisteredEventV1>>(),
                It.IsAny<CancellationToken>()
            ),
            Times.Exactly(4)
        );
    }

    private static async IAsyncEnumerable<Event> GenerateTestEvents(
        int lowerBound,
        int eventsCount,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        for (var i = lowerBound; i <= eventsCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var bookRegisteredEvent = new BookRegisteredEventV1(
                Guid.NewGuid(),
                $"Test Book {i}",
                $"Test Author {i}"
            );

            yield return new EventBuilder()
                .WithData(bookRegisteredEvent)
                .WithId((uint)i)
                .WithSubject(new Subject($"/books/{i}"))
                .Build();
        }
    }
}

