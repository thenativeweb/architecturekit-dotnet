using System;
using System.Threading;
using EventSourcingKit.Utils.TestContainers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static void AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<MongoDbConnectionOptions>? configureOptions = null
    )
    {
        var options =
            configuration.GetSection("MongoDb").Get<MongoDbConnectionOptions>()
            ?? throw new InvalidOperationException("MongoDb configuration section is missing.");

        configureOptions?.Invoke(options);

        var settings = MongoClientSettings.FromConnectionString(options.Url);

        var mongoClient = new MongoClient(settings);
        var database = mongoClient.GetDatabase(options.Database);

        services.AddSingleton(database);
        services.AddSingleton<CollectionNames>();

        MongoSetup.Run();
    }
}

public static class MongoSetup
{
    // This workaround is necessary for integration tests where the app runs
    // multiple times within the same process. If we'd register the serializers
    // twice, an exception is thrown by MongoDB.
    private static bool _hasMongoSetupRun;

    private static readonly Lock Lock = new();

    public static void Run()
    {
        lock (Lock)
        {
            if (_hasMongoSetupRun)
            {
                return;
            }

            BsonSerializer.RegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));

            _hasMongoSetupRun = true;
        }
    }
}

