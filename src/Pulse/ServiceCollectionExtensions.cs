using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pulse.Observing;
using Pulse.Replaying;
using Pulse.Store;

namespace Pulse;

public static class ServiceCollectionExtensions
{
  public static IServiceCollection AddPulse(
    this IServiceCollection services,
    IConfiguration configuration,
    Action<PulseOptions>? configureOptions = null
  )
  {
    services
      .AddOptions<PulseOptions>()
      .Bind(configuration.GetSection("Pulse"))
      .ValidateOnStart();

    if (configureOptions is not null)
    {
      services.PostConfigure(configureOptions);
    }

    services.AddSingleton<IEventVerificationOptionsProvider>(sp =>
      {
        var options = sp.GetRequiredService<IOptions<PulseOptions>>().Value;

        return new EventVerificationOptionsProvider(
          options.EventVerificationPolicy,
          options.PublicKeyFilePath
        );
      }
    );

    services.AddSingleton<IEventStore, EventStore>();
    services.AddSingleton<IEventDiscovery, EventDiscovery>();
    services.AddSingleton<IEventConverter, EventConverter>();
    services.AddSingleton<IEventTypeConverter, EventTypeConverter>();
    services.AddTransient(typeof(IReplayService<>), typeof(ReplayService<>));

    services.AddSingleton<IEventStoreObserver, EventStoreObserver>();
    services.AddHostedService<InitializationService>();

    return services;
  }
}
