using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ArchitectureKit.AspNetCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ArchitectureKit.Tests;

public class LogEventTests
{
    // The IDs and names are what operators filter and alert on, so they are pinned here (see
    // StoreLog and HttpApiLog for why they are set as they are).
    private static readonly (string Type, int Id, string Name, LogLevel Level)[] Expected =
    [
        ("StoreLog", 1, "ProjectionReadsAgain", LogLevel.Warning),
        ("StoreLog", 2, "UnnamedProjectionReadsAgain", LogLevel.Warning),
        ("StoreLog", 3, "ProjectionStopsTheApplication", LogLevel.Critical),
        ("StoreLog", 4, "UnnamedProjectionStopsTheApplication", LogLevel.Critical),
        ("HttpApiLog", 100, "Failed", LogLevel.Error),
        ("HttpApiLog", 101, "Refused", LogLevel.Information),
        ("HttpApiLog", 102, "AnsweredIncompletely", LogLevel.Error),
    ];

    public static TheoryData<string, int, string, LogLevel> Events
    {
        get
        {
            var events = new TheoryData<string, int, string, LogLevel>();
            foreach (var (type, id, name, level) in Expected)
            {
                events.Add(type, id, name, level);
            }

            return events;
        }
    }

    [Theory]
    [MemberData(nameof(Events))]
    public void LogsAnEventWithAnIdAndANameOfItsOwn(string type, int id, string name, LogLevel level)
    {
        var attribute = Assert.Single(LoggerMessages(), message => message.Type == type && message.Attribute.EventId == id).Attribute;

        Assert.Equal(name, attribute.EventName);
        Assert.Equal(level, attribute.Level);
    }

    [Fact]
    public void LogsNoEventsBeyondThoseItNames()
    {
        var logged = LoggerMessages().Select(message => (message.Type, message.Attribute.EventId));

        Assert.Equal(Expected.Select(expected => (expected.Type, expected.Id)).Order(), logged.Order());
    }

    private static IEnumerable<(string Type, LoggerMessageAttribute Attribute)> LoggerMessages() =>
        new[] { typeof(Store).Assembly, typeof(HttpApi).Assembly }
            .SelectMany(assembly => assembly.GetTypes())
            .SelectMany(type => type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .SelectMany(method => method.GetCustomAttributes<LoggerMessageAttribute>())
                .Select(attribute => (type.Name, attribute)));
}
