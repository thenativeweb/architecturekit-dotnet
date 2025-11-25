using System.Threading;

namespace Pulse.Tests.TestSetup;

public static class TestContext
{
    private static readonly TestContextInstance _current = new();

    public static TestContextInstance Current => _current;

    public class TestContextInstance
    {
        public CancellationToken CancellationToken { get; } = CancellationToken.None;
    }
}
