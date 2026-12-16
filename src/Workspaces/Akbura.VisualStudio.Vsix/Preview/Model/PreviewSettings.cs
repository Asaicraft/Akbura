using Akbura.Preview.Client;
using System;
using System.IO;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Explicit per-document preferences. Adaptive layout decisions never change these values.
/// </summary>
internal sealed class PreviewSettings
{
    public PreviewSettings() { }
    public int Version { get; set; } = 1;
    public bool CodeOnly { get; set; }
    public string Side { get; set; } = "Auto";
    public double Right { get; set; } = .44d;
    public double Bottom { get; set; } = .42d;
    public PreviewOptions Options { get; set; } = PreviewOptions.Default;

    internal bool Valid => Version == 1 && Side is "Auto" or "Right" or "Bottom" &&
        Right is > 0d and < 1d && Bottom is > 0d and < 1d && Options?.IsValid() == true;

    internal PreviewSettings Copy() => (PreviewSettings)MemberwiseClone();

    internal static bool Eligible(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile &&
        Path.IsPathRooted(path) && string.Equals(Path.GetExtension(path), ".akbura", StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(Path.GetFileName(path), "GlobalUsings.akbura", StringComparison.OrdinalIgnoreCase);

    internal string Layout(double width, double height, string? previous)
    {
        if (CodeOnly)
            return "Hidden";
        var right = width >= 666d && height >= 180d;
        var bottom = width >= 300d && height >= 366d;
        if (!right) return bottom ? "Bottom" : "Hidden";
        if (!bottom) return "Right";
        if (Side != "Auto") return Side;
        if (width >= 1000d) return "Right";
        if (width < 940d) return "Bottom";
        return previous is "Right" or "Bottom" ? previous : width >= 970d ? "Right" : "Bottom";
    }

    internal static double Clamp(bool right, double span, double size) =>
        Math.Max(right ? 306d : 186d, Math.Min(span - (right ? 360d : 180d), size));
}
