using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Coordinates both native slots of one editor. Only one slot contains the panel,
/// so dragging never replaces the buffer, the HwndHost or the running component.
/// </summary>
internal sealed class PreviewMargins
{
    private readonly IWpfTextViewHost _host;
    private readonly PreviewControl _panel;
    private readonly ITextDocument _document;
    private PreviewMargin? _right, _bottom;
    private readonly Thumb _grip = new() { Focusable = true, Background = Brushes.Transparent };
    private readonly Button _restore = new() { Content = "Preview", ToolTip = "Show preview", HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _sizeHint = new()
    {
        Text = "Enlarge the editor to show the preview.",
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(6d, 0d, 6d, 0d)
    };
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private string? _side;
    private bool _disposed;
    private bool _available;

    public static PreviewMargin? Attach(IWpfTextViewHost host, bool right)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var view = host.TextView;
        if (!view.Roles.Contains(PredefinedTextViewRoles.PrimaryDocument) ||
            !view.Roles.Contains(PredefinedTextViewRoles.Document) ||
            !view.TextDataModel.ContentType.IsOfType("Akbura") ||
            Package.GetGlobalService(typeof(SComponentModel)) is not IComponentModel services ||
            !services.GetService<ITextDocumentFactoryService>().TryGetTextDocument(view.TextDataModel.DocumentBuffer, out var document) ||
            !PreviewSettings.Eligible(document.FilePath))
            return null;
        if (view.Roles.Contains(PredefinedTextViewRoles.PreviewTextView) ||
            view.Roles.Contains(PredefinedTextViewRoles.EmbeddedPeekTextView) ||
            view.Roles.Contains(PredefinedTextViewRoles.EmbeddedPeekDiffTextView) ||
            view.Roles.Contains(PredefinedTextViewRoles.ChangePreview) ||
            view.Roles.Contains("DIFFERENCE") || view.Roles.Contains("DIFF"))
            return null;
        try
        {
            return view.Properties.GetOrCreateSingletonProperty(() => new PreviewMargins(host, document)).Add(right);
        }
        catch (Exception ex)
        {
            ActivityLog.LogError("Akbura Preview", ex.GetBaseException().Message);
            return null;
        }
    }

    private PreviewMargins(IWpfTextViewHost host, ITextDocument document)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _host = host;
        _document = document;
        _available = true;
        _panel = new PreviewControl(ServiceProvider.GlobalProvider, this);
        _panel.Connect(host.TextView, document);
        _restore.SetResourceReference(FrameworkElement.StyleProperty, VsResourceKeys.ButtonStyleKey);
        _restore.Click += (_, _) => Toggle();
        _sizeHint.SetResourceReference(TextBlock.ForegroundProperty, VsBrushes.ToolWindowTextKey);
        _sizeHint.ToolTip = _sizeHint.Text;
        _grip.Template = (ControlTemplate)_panel.Resources["SplitGrip"];
        _grip.ToolTip = "Resize preview. Use arrow keys to resize or Home to reset.";
        AutomationProperties.SetName(_grip, "Resize Akbura preview");
        _grip.DragDelta += (_, e) => Adjust(_side == "Right" ? e.HorizontalChange : e.VerticalChange);
        _grip.DragCompleted += (_, _) => _panel.Save();
        _grip.MouseDoubleClick += (_, _) => Reset();
        _grip.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Home) Reset();
            else if (e.Key is Key.Left or Key.Up or Key.Right or Key.Down)
            {
                Adjust(e.Key is Key.Left or Key.Up ? -16d : 16d);
                _panel.Save();
            }
            else return;
            e.Handled = true;
        };
        _resize.Tick += (_, _) => { _resize.Stop(); Arrange(); };
        host.HostControl.SizeChanged += OnSize;
        host.TextView.Closed += OnClosed;
        document.FileActionOccurred += FileChanged;
    }

    private void FileChanged(object sender, TextDocumentFileActionEventArgs e)
    {
        if ((e.FileActionType & FileActionTypes.DocumentRenamed) == 0) return;
        _available = PreviewSettings.Eligible(_document.FilePath);
        Arrange();
    }

    private PreviewMargin Add(bool right)
    {
        var margin = new PreviewMargin(this, right);
        if (right) _right = margin;
        else _bottom = margin;
        _resize.Start();
        return margin;
    }

    private void OnSize(object sender, SizeChangedEventArgs e)
    {
        _resize.Stop();
        _resize.Start();
    }

    internal void Toggle()
    {
        if (!_available || _disposed) return;
        _panel.Settings.CodeOnly = !_panel.Settings.CodeOnly;
        if (_panel.Settings.CodeOnly) _panel.HideInline();
        _panel.Save();
        Arrange();
    }

    private void Adjust(double delta)
    {
        var right = _side == "Right";
        var span = right ? _host.HostControl.ActualWidth : _host.HostControl.ActualHeight;
        if (span <= 0d) return;
        var settings = _panel.Settings;
        var size = PreviewSettings.Clamp(right, span, (right ? settings.Right : settings.Bottom) * span - delta);
        if (right) settings.Right = size / span;
        else settings.Bottom = size / span;
        Arrange();
    }

    internal void Reset()
    {
        if (_side == "Right") _panel.Settings.Right = .44d;
        else _panel.Settings.Bottom = .42d;
        _panel.Save();
        Arrange();
    }

    internal void Arrange()
    {
        if (_disposed || _host.TextView.IsClosed) return;
        var width = _host.HostControl.ActualWidth;
        var height = _host.HostControl.ActualHeight;
        var settings = _panel.Settings;
        var side = !_available ? "Unavailable" : settings.CodeOnly ? "CodeOnly" : settings.Layout(width, height, _side);
        var right = side == "Right";
        var slot = right ? _right : _bottom;
        if (slot == null) return;
        if (side != _side || slot.Root.Children.Count == 0)
        {
            _side = side;
            _panel.Split = right || side == "Bottom";
            Collapse(_right);
            Collapse(_bottom);
            if (!_available) return;
            if (!_panel.Split)
            {
                slot.Root.Height = 26d;
                slot.Root.Children.Add(settings.CodeOnly ? _restore : _sizeHint);
            }
            else
            {
                _grip.Tag = side;
                _panel.SetLayoutSide(right);
                _grip.Width = right ? 6d : double.NaN;
                _grip.Height = right ? double.NaN : 6d;
                _grip.Cursor = right ? Cursors.SizeWE : Cursors.SizeNS;
                _grip.BorderThickness = right ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
                _grip.SetResourceReference(Control.BorderBrushProperty, VsBrushes.ToolWindowBorderKey);
                DockPanel.SetDock(_grip, right ? Dock.Left : Dock.Top);
                slot.Root.Children.Add(_grip);
                slot.Root.Children.Add(_panel);
            }
            slot.Root.Visibility = Visibility.Visible;
        }
        if (right) slot.Root.Width = PreviewSettings.Clamp(true, width, width * settings.Right);
        else if (_panel.Split) slot.Root.Height = PreviewSettings.Clamp(false, height, height * settings.Bottom);
    }

    private static void Collapse(PreviewMargin? margin)
    {
        if (margin == null) return;
        margin.Root.Visibility = Visibility.Collapsed;
        margin.Root.Children.Clear();
    }

    internal void Remove(PreviewMargin margin)
    {
        Collapse(margin);
        if (_right == margin) _right = null;
        if (_bottom == margin) _bottom = null;
        if (_right == null && _bottom == null) OnClosed(this, EventArgs.Empty);
    }

    private void OnClosed(object sender, EventArgs args)
    {
        if (_disposed) return;
        _disposed = true;
        _resize.Stop();
        _host.HostControl.SizeChanged -= OnSize;
        _document.FileActionOccurred -= FileChanged;
        _host.TextView.Closed -= OnClosed;
        _host.TextView.Properties.RemoveProperty(typeof(PreviewMargins));
        _panel.Dispose();
    }
}
