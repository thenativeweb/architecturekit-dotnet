using System;

namespace Pulse.Annotations;

/// <summary>
///   Specifies the type of the event which data is the class being decorated
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EventTypeAttribute(
    string value
) : Attribute
{
    public string Value { get; } = value;
}
