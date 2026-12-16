using Akbura.Preview.Host;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Styling;
using Avalonia.Threading;
using System.Reflection;

namespace Akbura.Preview.Snapshot;

/// <summary>
/// Renders one component in the project's Avalonia application using a headless
/// top level so responsive styles observe the requested client width.
/// </summary>
internal static class SnapshotRenderer
{
    public static byte[] Render(Assembly project, Func<Control> createComponent, int width, int height, string theme)
    {
        var lifetime = PreviewApplication.Initialize(project, static builder => builder
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }));
        try
        {
            var component = createComponent();
            if (component is AkburaControl akbura)
                PreviewContent.InitializeRequiredParameters(akbura);

            var window = new Window
            {
                Width = width,
                Height = height,
                WindowDecorations = WindowDecorations.None,
                RequestedThemeVariant = theme switch
                {
                    "dark" => ThemeVariant.Dark,
                    "light" => ThemeVariant.Light,
                    _ => ThemeVariant.Default
                },
                Content = component
            };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame() ??
                    throw new InvalidOperationException("The preview did not produce a rendered frame.");
                if (frame.PixelSize != new PixelSize(width, height))
                    throw new InvalidOperationException($"Unexpected preview size {frame.PixelSize}.");

                using var png = new MemoryStream();
                frame.Save(png);
                return png.ToArray();
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            lifetime.MainWindow?.Close();
            (lifetime as IDisposable)?.Dispose();
        }
    }
}
