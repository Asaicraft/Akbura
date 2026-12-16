using System;
using System.Windows;
using System.Windows.Controls;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Measures hidden commands at natural width on every WPF measure pass. This
/// keeps the overflow boundary independent of the previous arrangement.
/// </summary>
internal sealed class PreviewToolbar : Panel
{
    internal PreviewControl? Owner { get; set; }
    internal PreviewToolbarLayout Layout { get; private set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var desired = 0d;
        var height = 0d;
        foreach (UIElement item in InternalChildren)
        {
            item.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            desired += item.DesiredSize.Width;
            height = Math.Max(height, item.DesiredSize.Height);
        }
        return new Size(Math.Min(desired, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Owner is not { } panel) return finalSize;
        var right = finalSize.Width;
        var pin = panel.Pin.DesiredSize.Width;
        var separator = panel.ZoomSeparator.DesiredSize.Width;
        var available = right - panel.StatusArea.DesiredSize.Width - pin -
            panel.More.DesiredSize.Width - panel.ZoomButton.DesiredSize.Width;
        Layout = new PreviewToolbarLayout(available, panel.LayoutButton.DesiredSize.Width,
            panel.CompactViewport.DesiredSize.Width, panel.ViewportButton.DesiredSize.Width,
            panel.ThemeButton.DesiredSize.Width, panel.Minus.DesiredSize.Width + panel.Plus.DesiredSize.Width,
            panel.RestartButton.DesiredSize.Width, separator);

        Place(panel.More, true);
        Place(panel.RestartButton, Layout.Restart);
        Place(panel.RestartSeparator, Layout.Restart);
        Place(panel.LayoutButton, Layout.Layout);
        Place(panel.ThemeButton, Layout.Theme);
        Place(panel.ViewSeparator, Layout.ShowViewSeparator);
        Place(panel.Plus, Layout.Steps);
        Place(panel.ZoomButton, true);
        Place(panel.Minus, Layout.Steps);
        Place(panel.ZoomSeparator, Layout.Viewport);
        Place(panel.ViewportButton, Layout.Label);
        Place(panel.CompactViewport, Layout.Viewport && !Layout.Label);
        Place(panel.Pin, pin > 0d);
        panel.StatusArea.Arrange(new Rect(0d, 0d, Math.Max(right, 0d), finalSize.Height));
        return finalSize;

        void Place(UIElement item, bool visible)
        {
            // Collapsed denotes an unavailable command, e.g. Layout in a tool window.
            if (item.Visibility == Visibility.Collapsed) return;
            if (!visible && item.IsKeyboardFocusWithin) panel.More.Focus();
            item.Visibility = visible ? Visibility.Visible : Visibility.Hidden;
            if (!visible) return;
            var width = item.DesiredSize.Width;
            right -= width;
            item.Arrange(new Rect(right, 0d, width, finalSize.Height));
        }
    }
}
