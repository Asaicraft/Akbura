using Avalonia.Controls;
using Avalonia.Threading;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Akbura.Playground.Browser;

/// <summary>Owns the UI side of the preview; it never runs a compiler or language service.</summary>
[SupportedOSPlatform("browser")]
public static partial class PreviewBridge
{
    private static ContentControl? _host;
    private static PreviewInstance? _preview;

    internal static void Attach(ContentControl host) => _host = host;

    [JSImport("reportPreviewReady", "playground")]
    internal static partial void ReportPreviewReady();

    /// <returns>An empty string on success, otherwise an error for the HTML diagnostics panel.</returns>
    [JSExport]
    public static string ShowPreview(string imageBase64, string componentTypeName)
    {
        try
        {
            Dispatcher.UIThread.VerifyAccess();
            var host = _host ?? throw new InvalidOperationException("The preview runtime is not ready.");
            var compilation = new PreviewCompilation([], Convert.FromBase64String(imageBase64), componentTypeName);
            var replacement = compilation.CreatePreview();
            var previous = _preview;
            try
            {
                host.Content = replacement.View;
                host.UpdateLayout();
            }
            catch
            {
                try
                {
                    host.Content = previous?.View;
                }
                finally
                {
                    replacement.Dispose();
                }
                throw;
            }

            _preview = replacement;
            previous?.Dispose();
            return string.Empty;
        }
        catch (Exception error)
        {
            return error.GetBaseException().Message;
        }
    }

    [JSExport]
    public static void ClearPreview()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (_host is { } host)
        {
            host.Content = null;
        }
        _preview?.Dispose();
        _preview = null;
    }
}
