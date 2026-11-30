using Akbura.Engine;
using Avalonia;
using Avalonia.Browser;
using System.Runtime.Versioning;

namespace Akbura.Playground.Browser;

[SupportedOSPlatform("browser")]
internal static class Program
{
    // The language worker creates its runtime without running Main. This entry
    // point belongs exclusively to the page's Avalonia preview runtime.
    private static async Task Main()
    {
        await AppBuilder.Configure<PreviewApplication>()
            .WithInterFont()
            .UseAkbura()
            .StartBrowserAppAsync("preview");

        PreviewBridge.ReportPreviewReady();
    }
}
