namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Allocates measured command widths in priority order. A separator is charged
/// only when both of its adjacent groups are present.
/// </summary>
internal readonly struct PreviewToolbarLayout
{
    internal bool Layout { get; }
    internal bool Viewport { get; }
    internal bool Label { get; }
    internal bool Theme { get; }
    internal bool Steps { get; }
    internal bool Restart { get; }
    internal bool ShowViewSeparator => Layout || Theme;

    internal PreviewToolbarLayout(double remaining, double layout, double icon, double viewport,
        double theme, double steps, double restart, double separator)
    {
        if (layout > 0d)
        {
            if (remaining < layout + separator) return;
            Layout = true;
            remaining -= layout + separator;
        }
        if (remaining < icon + separator) return;
        Viewport = true;
        remaining -= icon + separator;
        if (remaining < viewport - icon) return;
        Label = true;
        remaining -= viewport - icon;
        var themeWidth = theme + (Layout ? 0d : separator);
        if (remaining < themeWidth) return;
        Theme = true;
        remaining -= themeWidth;
        if (remaining < steps) return;
        Steps = true;
        remaining -= steps;
        Restart = restart > 0d && remaining >= restart + separator;
    }
}
