using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Pulse.Annotations;

namespace Pulse.Projecting;

public static class ServiceCollectionExtensions
{
  public static IServiceCollection AddCollectionProjection<T, TId>(
    this IServiceCollection services
  ) where T : ICollectionProjection<T, TId>, new()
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
      .GetMethod(nameof(ProjectorFactory.GetCollectionProjector))!
      .MakeGenericMethod(type, idType);

    var projectorFactory =
      (IServiceProvider sp) => projectorFactoryMethod.Invoke(null, [sp, eventTypes]);

    services.AddScoped(typeof(IProjector), projectorFactory!);

    return services;
  }

  private static class ProjectorFactory
  {
    public static CollectionProjector<T, TId> GetCollectionProjector<T, TId>(
      IServiceProvider serviceProvider,
      IEnumerable<Type> eventTypes
    ) where T : ICollectionProjection<T, TId>, new()
    {
      var genericType = typeof(ICollectionProjectionDataStore<,>).MakeGenericType(typeof(T), typeof(TId));
      var repo = (ICollectionProjectionDataStore<T, TId>)serviceProvider.GetRequiredService(genericType);
      
      var getIdMethod = typeof(T).GetMethod(nameof(T.GetId), BindingFlags.Public | BindingFlags.Static);
      
      var idSelector = (IdSelector<TId>)Delegate.CreateDelegate(typeof(IdSelector<TId>), getIdMethod!);
      
      return new CollectionProjector<T, TId>(repo, eventTypes, idSelector);
    }    
    
    public static InstanceProjector<T> GetInstanceProjector<T>(
      IServiceProvider serviceProvider,
      IEnumerable<Type> eventTypes
    ) where T : IInstanceProjection<T>, new()
    {
      var genericType = typeof(IInstanceProjectionDataStore<>).MakeGenericType(typeof(T));
      var repo = (IInstanceProjectionDataStore<T>)serviceProvider.GetRequiredService(genericType);
    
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
