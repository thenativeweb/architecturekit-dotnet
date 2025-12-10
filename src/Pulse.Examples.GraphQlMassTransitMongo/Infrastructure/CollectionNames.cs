using Pulse.Examples.GraphQlMassTransitMongo.Application.Books.Projections;

namespace Pulse.Examples.GraphQlMassTransitMongo.Infrastructure;

public class CollectionNames
{
    private static readonly Dictionary<Type, string> collections = new()
    {
        { typeof(Book), "books" }
    };

    public string GetNameFor<T>()
    {
        return collections[typeof(T)];
    }
}
