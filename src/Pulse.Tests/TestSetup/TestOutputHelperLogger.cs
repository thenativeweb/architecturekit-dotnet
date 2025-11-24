using Microsoft.Extensions.Logging;
using Xunit;

namespace Pulse.Tests.TestSetup;

public class TestOutputLogger<T>(
        ITestOutputHelper testOutputHelper
) : ILogger<T>
{
        public IDisposable BeginScope<TState>(TState state) => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception, string> formatter
        )
        {
            testOutputHelper.WriteLine($"{logLevel}: {formatter(state, exception)}");

            if (exception is not null)
            {
                testOutputHelper.WriteLine(exception.ToString());
            }
        }
}
