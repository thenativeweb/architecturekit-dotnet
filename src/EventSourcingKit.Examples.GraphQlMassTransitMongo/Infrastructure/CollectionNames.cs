using System;
using System.Collections.Generic;
using EventSourcingKit.Examples.GraphQlMassTransitMongo.Domain.ReadModel.Projections.Catalog;

namespace EventSourcingKit.Examples.GraphQlMassTransitMongo.Infrastructure;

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
