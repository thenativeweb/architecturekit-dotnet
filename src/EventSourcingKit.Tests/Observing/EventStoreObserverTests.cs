using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using EventSourcingDb;
using EventSourcingDb.Types;
using EventSourcingKit.Defaults;
using EventSourcingKit.Observing;
using EventSourcingKit.Projecting;
using EventSourcingKit.Store;
using EventSourcingKit.Tests.TestDomain.Events;
using EventSourcingKit.Tests.TestSetup;
using EventSourcingKit.Utils;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Moq.Language;
using Xunit;

namespace EventSourcingKit.Tests.Observing;

public class EventStoreObserverTests(
    ITestOutputHelper testOutputHelper
)
{
    [Fact]
    public async Task ObservationIsResilient()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(10);
        var logger = new TestOutputLogger<EventStoreObserver>(testOutputHelper);

        var eventStoreMock = new Mock<IEventStore>();
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("0", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(0, 1, cancellationToken));
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("1", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(1, 2, cancellationToken));

        var projectorMock = new Mock<IProjector>();
        var exception = new Exception("Projection failed for some reasons.");
        const int simulatedDelayInMs = 2000;
        projectorMock
            .SetupSequence(p => p.Project(It.IsAny<Event<BookRegisteredEventV1>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.Delay(simulatedDelayInMs, cancellationToken)) // Successfully process event 0 with simulated delay
            .ThrowsAsync(exception) // Fail on event 1
            .Returns(async () =>
                {
                    await Task.Delay(simulatedDelayInMs, cancellationToken);

                    throw exception;
                }
            ) // Fail again on event 1 (retry), afterward observation stops due to max retry attempts reached
            .Returns(Task.Delay(simulatedDelayInMs, cancellationToken)) // Successfully process event 1 with simulated delay after restarting the observations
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
        observer.States.Last().Should().BeOfType<NotYetStartedState>();

        await observer.Start(cancellationToken);

        // After starting, the state is observing
        observer.States.Last().Should().BeOfType<ObservingState>();

        // Wait until event 1 has failed and the observer went into retry.
        // Reaching FailedWillRetryState guarantees that:
        //   - ObserveEvents("0") was called exactly once
        //   - Project(Id=0) was called successfully
        //   - Project(Id=1) was called and threw
        await WaitForStateAsync<FailedWillRetryState>(observer, timeout, cancellationToken);

        eventStoreMock
            .Verify(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("0", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                ), Times.Once
            );

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 0),
                It.IsAny<CancellationToken>()
            ),
            Times.Once
        );

        var failedWillRetryState = observer.States.OfType<FailedWillRetryState>().Last();
        failedWillRetryState.Exception.Should().Be(exception);
        failedWillRetryState.MaxRetryAttempts.Should().Be(policy.MaxRetryAttempts);
        failedWillRetryState.RetryCount.Should().Be(1);

        // Wait until event 1 has failed twice and the observer stops after max retries.
        // Reaching StoppedAfterRetryState guarantees Project(Id=1) was called twice.
        await WaitForStateAsync<StoppedAfterRetryState>(observer, timeout, cancellationToken);

        var checkpointStore = serviceProvider.GetRequiredService<ICheckpointStore>();
        var lastCheckpoint = await checkpointStore.GetLastCheckpoint(cancellationToken);
        lastCheckpoint.EventId.Should().Be(0);

        // Restart the observer - event 1 now succeeds and event 2 gets processed.
        await observer.Start(cancellationToken);

        // Reaching CompletedState guarantees that:
        //   - ObserveEvents("1") was called twice (retry run + restart)
        //   - Project(Id=1) was called three times (2 failures + 1 success)
        //   - Project(Id=2) was called once
        await WaitForStateAsync<CompletedState>(observer, timeout, cancellationToken);

        eventStoreMock
            .Verify(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("1", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                ), Times.Exactly(2)
            );

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 1),
                It.IsAny<CancellationToken>()
            ),
            Times.Exactly(3)
        );

        projectorMock.Verify(
            p => p.Project(
                It.Is<Event<BookRegisteredEventV1>>(e => e.Id == 2),
                It.IsAny<CancellationToken>()
            ),
            Times.Once
        );

        lastCheckpoint = await checkpointStore.GetLastCheckpoint(cancellationToken);
        lastCheckpoint.EventId.Should().Be(2);

        observer.States.Last().Should().BeOfType<CompletedState>();
    }

    public enum BrokenConnection
    {
        Stalled,
        EndedByServer
    }

    [Theory]
    [InlineData(BrokenConnection.Stalled)]
    [InlineData(BrokenConnection.EndedByServer)]
    public async Task ObservationReconnectsAfterTheConnectionBreaksOff(BrokenConnection brokenConnection)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(10);
        var logger = new TestOutputLogger<EventStoreObserver>(testOutputHelper);

        // These are the exceptions the client SDK throws when nothing arrives from
        // the server for too long, and when the server ends an observation, which
        // never ends on its own.
        Exception exception = brokenConnection switch
        {
            BrokenConnection.Stalled => new ConnectionStalledException("Nothing arrived from the server for 30 seconds."),
            BrokenConnection.EndedByServer => new HttpIOException(HttpRequestError.ResponseEnded, "The stream ended before it was complete."),
            _ => throw new ArgumentOutOfRangeException(nameof(brokenConnection), brokenConnection, null)
        };

        var eventStoreMock = new Mock<IEventStore>();
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("0", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEventsThenFail(0, 0, exception, cancellationToken));
        eventStoreMock
            .Setup(s => s.ObserveEvents(
                    new Subject("/"),
                    new ObserveEventsOptions(true, new Bound("1", BoundType.Inclusive)),
                    It.IsAny<CancellationToken>()
                )
            )
            .Returns(GenerateTestEvents(1, 2, cancellationToken));

        var projectorMock = new Mock<IProjector>();
        projectorMock
            .Setup(p => p.Project(It.IsAny<Event<BookRegisteredEventV1>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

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

        await observer.Start(cancellationToken);

        // The second observation ends once its events are delivered, which only a
        // mock does, so reaching CompletedState shows the observer went on reading.
        await WaitForStateAsync<CompletedState>(observer, timeout, cancellationToken);

        observer.States.OfType<FailedWillRetryState>()
            .Should().ContainSingle()
            .Which.Exception.Should().Be(exception);

        observer.States.Should().NotContain(state => state is StoppedState || state is StoppedAfterRetryState);

        var checkpointStore = serviceProvider.GetRequiredService<ICheckpointStore>();
        var lastCheckpoint = await checkpointStore.GetLastCheckpoint(cancellationToken);
        lastCheckpoint.EventId.Should().Be(2);
    }

    private static async IAsyncEnumerable<Event> GenerateTestEventsThenFail(
        int startEventId,
        int eventsCount,
        Exception exception,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        await foreach (var @event in GenerateTestEvents(startEventId, eventsCount, cancellationToken))
        {
            yield return @event;
        }

        throw exception;
    }

    private static async Task WaitForStateAsync<TState>(
        EventStoreObserver observer,
        TimeSpan timeout,
        CancellationToken cancellationToken
    ) where TState : ObserverState
    {
        var tcs = new TaskCompletionSource();
        void Handler(ObserverState state)
        {
            if (state is TState)
            {
                tcs.TrySetResult();
            }
        }

        observer.StateChanged += Handler;
        try
        {
            if (observer.States.OfType<TState>().Any())
            {
                return;
            }
            await tcs.Task.WaitAsync(timeout, cancellationToken);
        }
        finally
        {
            observer.StateChanged -= Handler;
        }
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
