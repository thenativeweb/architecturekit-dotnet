using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Pulse.Projecting;

public static class ServiceCollectionExtensions
{
  public static IServiceCollection AddIdentifiedProjection<T, TId>(
    this IServiceCollection services
  ) where T : IIdProjection<T, TId>, new()
  {
    var type = typeof(T);
    var idType = typeof(TId);

    var eventTypes = type
      .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
      .Where(m => m.Name == nameof(IReplayable<T>.Apply))
      .SelectMany(m => m.GetParameters())
      .Select(p => p.ParameterType)
      .Distinct();

    var projectorFactoryMethod = typeof(ProjectorFactory)
      .GetMethod(nameof(ProjectorFactory.GetIdentifiedProjector))!
      .MakeGenericMethod(type, idType);

    var projectorFactory =
      (IServiceProvider sp) => projectorFactoryMethod.Invoke(null, [sp, eventTypes]);

    services.AddScoped(typeof(IProjector), projectorFactory!);

    return services;
  }

  private static class ProjectorFactory
  {
    public static IdProjector<T, TId> GetIdentifiedProjector<T, TId>(
      IServiceProvider serviceProvider,
      IEnumerable<Type> eventTypes
    ) where T : IIdProjection<T, TId>, new()
    {
      var genericType = typeof(IIdProjectionRepository<,>).MakeGenericType(typeof(T), typeof(TId));
      var repo = (IIdProjectionRepository<T, TId>)serviceProvider.GetRequiredService(genericType);
      
      var getIdMethod = typeof(T).GetMethod(nameof(T.GetId), BindingFlags.Public | BindingFlags.Static);
      
      var idSelector = (IdSelector<TId>)Delegate.CreateDelegate(typeof(IdSelector<TId>), getIdMethod!);
      
      return new IdProjector<T, TId>(repo, eventTypes, idSelector);
    }    
    
    public static InstanceProjector<T> GetInstanceProjector<T>(
      IServiceProvider serviceProvider,
      IEnumerable<Type> eventTypes
    ) where T : IInstanceProjection<T>, new()
    {
      var genericType = typeof(IInstanceProjectionRepository<>).MakeGenericType(typeof(T));
      var repo = (IInstanceProjectionRepository<T>)serviceProvider.GetRequiredService(genericType);
    
      return new InstanceProjector<T>(repo, eventTypes);
    }
  }
  
  public static IServiceCollection AddInstanceProjection<T>(
    this IServiceCollection services
  ) where T : IInstanceProjection<T>, new()
  {
    var type = typeof(T);
  
    var eventTypes = type
      .GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
      .Where(m => m.Name == nameof(IReplayable<T>.Apply))
      .SelectMany(m => m.GetParameters())
      .Select(p => p.ParameterType)
      .Distinct()
      .ToList();
  
    var projectorFactoryMethod = typeof(ProjectorFactory)
      .GetMethod(nameof(ProjectorFactory.GetInstanceProjector))!
      .MakeGenericMethod(type);
  
    var projectorFactory =
      (IServiceProvider sp) => projectorFactoryMethod.Invoke(null, [sp, eventTypes]);
  
    services.AddScoped(typeof(IProjector), projectorFactory!);
  
    return services;
  }
}
