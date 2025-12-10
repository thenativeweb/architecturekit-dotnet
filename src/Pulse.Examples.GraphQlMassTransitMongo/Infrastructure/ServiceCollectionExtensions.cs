using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;
using Pulse.Utils.TestContainers;

namespace Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;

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

        BsonSerializer.RegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));
    }
}
