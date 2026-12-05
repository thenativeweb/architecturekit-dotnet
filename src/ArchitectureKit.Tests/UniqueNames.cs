using System;

namespace ArchitectureKit.Tests;

// A registered schema can never change, and all tests share one database, so every test that
// registers a schema or writes events works on an event type and a subject of its own.
public static class UniqueNames
{
    public static string EventType(string name) => $"io.architecturekit.test.{name}.{Guid.NewGuid():N}";

    public static string Subject(string name) => $"/test/{name}/{Guid.NewGuid():N}";
}
