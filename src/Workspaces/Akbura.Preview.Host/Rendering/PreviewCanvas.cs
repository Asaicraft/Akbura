using Akbura.Preview.Client;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace Akbura.Preview.Host;

/// <summary>
/// Lays out a finite logical surface and scales its rendering and hit testing together.
/// The outer scroll viewer sees only the scaled extent.
/// </summary>
internal sealed class PreviewCanvas : Decorator
{
    private readonly ScaleTransform _scale = new();
    private readonly ThemeVariantScope _scope;
    private PreviewOptions _options = PreviewOptions.Default;
    internal double Zoom => _scale.ScaleX;

    public PreviewCanvas(Panel viewport)
    {
        Child = _scope = new ThemeVariantScope
        {
            Child = viewport,
            ClipToBounds = true,
            RenderTransformOrigin = RelativePoint.TopLeft,
            RenderTransform = _scale,
        };
    }

    public void Configure(PreviewOptions options, ScrollViewer scroller)
    {
        if (!options.IsValid() || options.Matches(_options))
            return;
        _options = options;
        _scope.RequestedThemeVariant = options.Theme switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        var scroll = options.Viewport == "fixed" && options.ZoomMode == "manual";
        scroller.HorizontalScrollBarVisibility = scroller.VerticalScrollBarVisibility =
            scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        InvalidateMeasure();
    }

    private Size LogicalSize(Size area, out double zoom)
    {
        zoom = _options.ZoomMode == "fit" ? 1d : _options.ZoomPercent / 100d;
        if (_options.Viewport == "fixed")
        {
            if (_options.ZoomMode == "fit" && area.Width > 0d && area.Height > 0d)
                zoom = Math.Min(area.Width / _options.Width, area.Height / _options.Height);
            return new Size(_options.Width, _options.Height);
        }
        return new Size(area.Width / zoom, area.Height / zoom);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var logical = LogicalSize(availableSize, out var zoom);
        _scope.Measure(logical);
        return logical * zoom;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var logical = LogicalSize(finalSize, out var zoom);
        _scale.ScaleX = _scale.ScaleY = zoom;
        var extent = logical * zoom;
        _scope.Arrange(new Rect((finalSize.Width - extent.Width) / 2d,
            (finalSize.Height - extent.Height) / 2d, logical.Width, logical.Height));
        return finalSize;
    }
}
