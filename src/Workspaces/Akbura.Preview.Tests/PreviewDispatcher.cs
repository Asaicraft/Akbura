using Avalonia.Headless;

namespace Akbura.Preview.Tests;

/// <summary>
/// Keeps one dispatcher thread for the test class. Each dispatch still creates
/// an isolated application and each test closes its own window.
/// </summary>
public sealed class PreviewDispatcher : IDisposable
{
    internal HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(PreviewContentTests));

    public void Dispose() => Session.Dispose();
}
