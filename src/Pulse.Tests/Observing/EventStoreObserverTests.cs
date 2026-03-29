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
    public async Task ObservationIsResilient()
    {
        var logger = new TestOutputLogger<EventStoreObserver>(testOutputHelper);

        var eventStoreMock = new Mock<IEventStore>();
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("0", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(0, 1, TestContext.Current.CancellationToken));
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("1", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(1, 2, TestContext.Current.CancellationToken));

        var projectorMock = new Mock<IProjector>();
        var exception = new Exception("Projection failed for some reasons.");
        const int simulatedDelayInMs = 2000;
        projectorMock
            .SetupSequence(p => p.Project(It.IsAny<Event<BookRegisteredEventV1>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.Delay(simulatedDelayInMs, TestContext.Current.CancellationToken)) // Successfully process event 0 with simulated delay
            .ThrowsAsync(exception) // Fail on event 1
            .Returns(async () =>
                {
                    await Task.Delay(simulatedDelayInMs, TestContext.Current.CancellationToken);

                    throw exception;
                }
            ) // Fail again on event 1 (retry), afterward observation stops due to max retry attempts reached
            .Returns(Task.Delay(simulatedDelayInMs, TestContext.Current.CancellationToken)) // Successfully process event 1 with simulated delay after restarting the observations
            .Returns(Task.CompletedTask) // Successfully process event 2 on retry
            .Returns(Task.CompletedTask); // Successfully process event 3

        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton(eventStoreMock.Object);
        serviceCollection.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
        serviceCollection.AddScoped(_ => projectorMock.Object);

        var serviceProvider = serviceCollection.BuildServiceProvider();

        var policy = new ObservationRetryPolicy
        {
            MaxRetryAttempts = 1,
            InitialDelayInMs = 10,
            BackOffFactor = 1,
            MaxDelayInMs = 100
        };
        var observer = new EventStoreObserver(
            logger,
            serviceProvider,
            policy
        );

        // Before starting, the observer is not started yet (default state)
        observer.States.Last().Should().BeOfType<NotStartedYetState>();

        await observer.Start(TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        // After starting, observe events is called initially
        eventStoreMock
            .Verify(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("0", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                ), Times.Once
            );

        // After starting, the state is observing
        observer.States.Last().Should().BeOfType<ObservingState>();

        // Event 0 is processed successfully without simulated delay
        await Task.Delay(50, TestContext.Current.CancellationToken);

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 0),
                It.IsAny<CancellationToken>()
            ),
            Times.Once
        );

        // Before event 1 fails, the state is still observing
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        observer.States.Last().Should().BeOfType<ObservingState>();

        // After event 1 failed by exception, we retry according to the policy and set the state to failed will retry
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var lastState = observer.States.Last();
        lastState.Should().BeOfType<FailedWillRetryState>();
        var failedWillRetryState = (FailedWillRetryState)lastState;
        failedWillRetryState.Exception.Should().Be(exception);
        failedWillRetryState.MaxRetryAttempts.Should().Be(policy.MaxRetryAttempts);
        failedWillRetryState.RetryCount.Should().Be(1);

        // After event 1 failed twice, we stop according to the policy of max 1 retry
        await Task.Delay(2000, TestContext.Current.CancellationToken);
        // lastState.Should().BeOfType<FailedAfterRetryState>();


        var checkpointStore = serviceProvider.GetRequiredService<ICheckpointStore>();
        var lastCheckpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        lastCheckpoint.EventId.Should().Be(0);

        observer.States.Last().Should().BeOfType<FailedAfterRetryState>();
        observer.States.Last().As<FailedAfterRetryState>().Exception.Should().Be(exception);


        await observer.Start(TestContext.Current.CancellationToken);
        await Task.Delay(10, TestContext.Current.CancellationToken);

        eventStoreMock
            .Verify(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("1", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                ), Times.Exactly(2) // One call as part of the the retry and one when restarting
            );

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 1),
                It.IsAny<CancellationToken>()
            ),
            Times.Exactly(3) // 2 Failures and 1 for getting processed successfully
        );

        var observeSecondCompletion = async () => await observer.Completion;
        await observeSecondCompletion.Should().NotThrowAsync();

        observer.States.Last().Should().BeOfType<CompletedState>();
        lastCheckpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
        lastCheckpoint.EventId.Should().Be(2);

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 2),
                It.IsAny<CancellationToken>()
            ),
            Times.Once // Event 2 gets processed successfully
        );
    }

    private static async IAsyncEnumerable<Event> GenerateTestEvents(
        int startEventId,
        int eventsCount,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        for (var i = startEventId; i <= eventsCount; i++)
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

