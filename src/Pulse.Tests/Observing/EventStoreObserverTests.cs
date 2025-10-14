using System.Runtime.CompilerServices;
using EventSourcingDb.Types;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Store;
using Pulse.Tests.TestDomain.Events;
using Xunit;

namespace Pulse.Tests.Observing;

public class EventStoreObserverTests
{
  [Fact]
  public async Task ObserverSetsException()
  {
    var loggerMock = new Mock<ILogger<EventStoreObserver>>();
    var eventStoreMock = new Mock<IEventStore>();
    eventStoreMock
      .Setup(s => s.ObserveEvents(
          It.IsAny<Subject>(),
          It.IsAny<ObserveEventsOptions>(),
          It.IsAny<CancellationToken>()
        )
      )
      .Returns(GenerateTestEvents(TestContext.Current.CancellationToken));

    var projectorMock = new Mock<IProjector>();
    var exception = new Exception("Projection failed");
    projectorMock
      .SetupSequence(p => p.Project(It.IsAny<Event>(), It.IsAny<CancellationToken>()))
      .Returns(Task.Delay(2000))
      .ThrowsAsync(exception)
      .Returns(Task.CompletedTask);

    var serviceCollection = new ServiceCollection();
    serviceCollection.AddSingleton(eventStoreMock.Object);
    serviceCollection.AddSingleton(loggerMock.Object);
    serviceCollection.AddSingleton<ICheckpointStore, InMemoryCheckpointStore>();
    serviceCollection.AddScoped<IProjector>(_ => projectorMock.Object);

    var serviceProvider = serviceCollection.BuildServiceProvider();

    var observer = new EventStoreObserver(
      loggerMock.Object,
      serviceProvider
    );

    observer.State.Should().BeOfType<NotStartedYetState>();
    await observer.Start(TestContext.Current.CancellationToken);

    await Task.Delay(1000);
    observer.State.Should().BeOfType<ObservingState>();

    var observe = async () => await observer.Completion;

    await observe.Should().ThrowAsync<Exception>();

    var checkpointStore = serviceProvider.GetRequiredService<ICheckpointStore>();
    var lastCheckpoint = await checkpointStore.GetLastCheckpoint(TestContext.Current.CancellationToken);
    lastCheckpoint.EventId.Should().Be(1);

    observer.State.Should().BeOfType<FailedState>();
    observer.State.As<FailedState>().Exception.Should().Be(exception);

    projectorMock.Verify(
      p => p.Project(
        It.Is<Event>(e => e.Id == 1),
        It.IsAny<CancellationToken>()
      ),
      Times.Once
    );
  }

  private static async IAsyncEnumerable<Event> GenerateTestEvents(
    [EnumeratorCancellation] CancellationToken cancellationToken = default
  )
  {
    const int eventCount = 10;

    for (int i = 1; i <= eventCount; i++)
    {
      cancellationToken.ThrowIfCancellationRequested();

      yield return new Event
      {
        Data = new BookRegisteredEventV1(
          (uint)i,
          $"Title {i}",
          $"Author {i}"
        ),
        Id = (uint)i,
        Time = DateTimeOffset.UtcNow,
        Source = "com.example",
        Type = EventType.Of<BookRegisteredEventV1>(),
        Subject = new Subject($"/books/{i}"),
        Integrity = new EventIntegrity
        {
          Signature = null,
          Hash = null
        }
      };
    }
  }
}
