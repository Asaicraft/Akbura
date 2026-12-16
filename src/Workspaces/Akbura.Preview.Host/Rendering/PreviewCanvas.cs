using Akbura.Preview.Client;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform;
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
    private readonly Border _outline = new()
    {
        IsHitTestVisible = false,
        IsVisible = false,
        BorderThickness = new Thickness(1d)
    };
    private IBrush _field = Brushes.Transparent;
    private IBrush _paper = Brushes.Transparent;
    private DrawingBrush? _dots;
    private DrawingBrush? _paperDots;
    private long _displayRevision;
    private (long Revision, double Zoom) _reported;
    private PreviewOptions _options = PreviewOptions.Default;
    internal double Zoom => _scale.ScaleX;
    internal event Action<long, double>? ZoomChanged;

    public PreviewCanvas(Panel viewport)
    {
        Child = _scope = new ThemeVariantScope
        {
            Child = viewport,
            ClipToBounds = true,
            RenderTransformOrigin = RelativePoint.TopLeft,
            RenderTransform = _scale,
        };
        // A sibling drawn above the component keeps the line one DIP wide at any zoom.
        VisualChildren.Add(_outline);
        _scope.ActualThemeVariantChanged += (_, _) =>
        {
            SetPalette(_options);
            InvalidateVisual();
        };
        SetPalette(_options);
    }

    public void TrackDisplay(long revision)
    {
        _displayRevision = revision;
        InvalidateArrange();
    }

    public void Configure(PreviewOptions options, ScrollViewer scroller)
    {
        if (!options.IsValid() || options.Matches(_options))
            return;
        var refreshPalette = options.ShellTheme != _options.ShellTheme ||
            options.CanvasDots != _options.CanvasDots || options.Viewport != _options.Viewport;
        _options = options;
        _outline.IsVisible = options.Viewport == "fixed";
        _scope.RequestedThemeVariant = options.Theme switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        if (refreshPalette) SetPalette(options);
        var scroll = options.Viewport == "fixed" && options.ZoomMode == "manual";
        scroller.HorizontalScrollBarVisibility = scroller.VerticalScrollBarVisibility =
            scroll ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void SetPalette(PreviewOptions options)
    {
        var colors = Application.Current?.PlatformSettings?.GetColorValues();
        if (options.ShellTheme == "highContrast" || colors?.ContrastPreference == ColorContrastPreference.High)
        {
            _field = _paper = new SolidColorBrush(Color.FromUInt32((uint)System.Drawing.SystemColors.Window.ToArgb()));
            _outline.BorderBrush = new SolidColorBrush(Color.FromUInt32((uint)System.Drawing.SystemColors.WindowText.ToArgb()));
            _paperDots = _dots = null;
            return;
        }

        var dark = options.ShellTheme == "dark" ||
            options.ShellTheme == "system" && colors?.ThemeVariant == PlatformThemeVariant.Dark;
        _field = new SolidColorBrush(dark ? 0xFF121419 : 0xFFF0F2F5);
        // Transparent project controls rely on a legible backing even when the IDE
        // and component use opposite themes. Leave the root's own brushes untouched.
        var paperDark = _scope.ActualThemeVariant == ThemeVariant.Dark;
        _paper = options.Viewport == "fixed"
            ? new SolidColorBrush(paperDark ? 0xFF1C1F24 : 0xFFFFFFFF)
            : new SolidColorBrush(paperDark ? 0xFF121419 : 0xFFF0F2F5);
        _outline.BorderBrush = new SolidColorBrush(dark ? 0xFF737F92 : 0xFF788395);
        _dots = options.CanvasDots ? CreateTile(dark) : null;
        _paperDots = !options.CanvasDots || paperDark == dark ? _dots : CreateTile(paperDark);
    }

    private static DrawingBrush CreateTile(bool dark)
    {
        var tile = new DrawingGroup();
        using (var context = tile.Open())
        {
            context.FillRectangle(Brushes.Transparent, new Rect(0d, 0d, 18d, 18d));
            var brush = new SolidColorBrush(dark ? 0xFF343943 : 0xFFC4CBD5);
            context.DrawEllipse(brush, null, new Point(9d, 9d), 1d, 1d);
        }
        return new DrawingBrush(tile)
        {
            DestinationRect = new RelativeRect(0d, 0d, 18d, 18d, RelativeUnit.Absolute),
            TileMode = TileMode.Tile
        };
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (_outline.IsVisible)
        {
            context.FillRectangle(_field, bounds);
            if (_dots != null) context.FillRectangle(_dots, bounds);
            bounds = _outline.Bounds;
        }
        context.FillRectangle(_paper, bounds);
        if (_paperDots != null) context.FillRectangle(_paperDots, bounds);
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
        _outline.Measure(logical * zoom);
        return logical * zoom;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var logical = LogicalSize(finalSize, out var zoom);
        _scale.ScaleX = _scale.ScaleY = zoom;
        var extent = logical * zoom;
        var origin = new Point((finalSize.Width - extent.Width) / 2d, (finalSize.Height - extent.Height) / 2d);
        _scope.Arrange(new Rect(origin, logical));
        var frame = new Rect(origin, extent);
        if (_outline.IsVisible && _outline.Bounds != frame) InvalidateVisual();
        _outline.Arrange(frame);
        if (_displayRevision > 0 && _reported != (_displayRevision, zoom) &&
            finalSize.Width > 0d && finalSize.Height > 0d && double.IsFinite(zoom) && zoom > 0d)
        {
            _reported = (_displayRevision, zoom);
            ZoomChanged?.Invoke(_displayRevision, zoom);
        }
        return finalSize;
    }
}
