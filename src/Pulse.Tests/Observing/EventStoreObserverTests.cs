using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Pulse.Observing;
using Pulse.Projecting;
using Pulse.Store;
using Xunit;

namespace Pulse.Tests.Observing;

public class EventStoreObserverTests
{
  [Fact]
  public async Task ObserverSetsException()
  {
    var loggerMock = new Mock<ILogger<EventStoreObserver>>();
    var eventStoreMock = new Mock<IEventStore>();

    var projectorMock = new Mock<IProjector>();
    projectorMock
      .Setup(p => p.Project(It.IsAny<Event>(), It.IsAny<CancellationToken>()))
      .ThrowsAsync(new Exception("Projection failed"));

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

    await observer.Start(CancellationToken.None);

    var observe = async () => await observer.Completion;

    await observe.Should().ThrowAsync<Exception>();
  }
}
