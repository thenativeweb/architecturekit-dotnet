namespace Pulse;

/// <summary>
///   Annotates the event type
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class EventTypeAttribute(
  string value
) : Attribute
{
  public string Value { get; } = value;
}
