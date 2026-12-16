using Microsoft.VisualStudio.Text.Editor;
using System;
using System.Windows;
using System.Windows.Controls;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Reserves space only when this side owns the document's shared preview.
/// </summary>
internal sealed class PreviewMargin(PreviewMargins owner, bool right) : IWpfTextViewMargin
{
    internal const string RightName = "AkburaPreviewRight";
    internal const string BottomName = "AkburaPreviewBottom";
    internal readonly DockPanel Root = new() { Visibility = Visibility.Collapsed, ClipToBounds = true };
    private bool _disposed;
    public FrameworkElement VisualElement => Root;
    public bool Enabled => !_disposed && Root.Visibility == Visibility.Visible;
    public double MarginSize => !Enabled ? 0d : right ? Root.ActualWidth : Root.ActualHeight;

    public ITextViewMargin? GetTextViewMargin(string marginName) =>
        string.Equals(marginName, right ? RightName : BottomName, StringComparison.OrdinalIgnoreCase) ? this : null;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        owner.Remove(this);
    }
}
