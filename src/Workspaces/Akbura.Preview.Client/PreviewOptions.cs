namespace Akbura.Preview.Client;

/// <summary>
/// Immutable logical viewport, zoom and theme for a single preview canvas.
/// </summary>
public sealed class PreviewOptions(
    string viewport = "fill", int width = 0, int height = 0,
    string zoomMode = "manual", int zoomPercent = 100, string theme = "project")
{
    public static PreviewOptions Default { get; } = new();
    public string Viewport { get; } = viewport;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public string ZoomMode { get; } = zoomMode;
    public int ZoomPercent { get; } = zoomPercent;
    public string Theme { get; } = theme;

    public bool IsValid() =>
        (Viewport == "fill" && Width == 0 && Height == 0 ||
         Viewport == "fixed" && Width is >= 64 and <= 8192 && Height is >= 64 and <= 8192) &&
        ZoomMode is "manual" or "fit" && ZoomPercent is >= 25 and <= 400 &&
        Theme is "project" or "light" or "dark";

    public bool Matches(PreviewOptions? other) => other != null &&
        other.Viewport == Viewport && other.Width == Width && other.Height == Height &&
        other.ZoomMode == ZoomMode && other.ZoomPercent == ZoomPercent && other.Theme == Theme;
}
