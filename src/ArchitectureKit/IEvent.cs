namespace ArchitectureKit;

/// <summary>
/// An event, of any event type. Use it where events of different types come together, such as
/// in the list of events a decision yields; implement <see cref="IEvent{TSelf}"/> to declare an
/// event type.
/// </summary>
public interface IEvent
{
}

/// <summary>
/// An event of the event type <typeparamref name="TSelf"/>, which names its event type, such as
/// <c>io.example.library.book-borrowed</c>, under which its events are stored.
/// </summary>
/// <remarks>
/// <para>
/// The event type belongs to the type rather than to an event, so it is a static member, and the
/// compiler refuses a type that does not declare it. A type that names another type as itself,
/// without deriving from it, compiles, but the kit refuses its events, since it declares no event
/// type of its own.
/// </para>
/// <para>
/// The data of an event is written as JSON by the options of the kit, and the database checks it
/// against the schema of the event type (see <see cref="EventSchema.Of{TEvent}"/>): the own schema
/// of the event, if it implements <see cref="IDescribesSchema"/>, and the derived one otherwise.
/// </para>
/// </remarks>
/// <typeparam name="TSelf">The type of the event itself.</typeparam>
public interface IEvent<TSelf> : IEvent where TSelf : IEvent<TSelf>
{
    /// <summary>
    /// Gets the event type, under which the events of this type are stored.
    /// </summary>
    static abstract string EventType { get; }
}
