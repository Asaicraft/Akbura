using Akbura.Preview.Client;
using Microsoft.VisualStudio.Shell;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Shares menu builders and actions between direct toolbar buttons and overflow.
/// Native popups remain above the embedded child HWND.
/// </summary>
internal sealed partial class PreviewControl
{
    private string RestartTitle => _session?.Slot.Permission == "unknown" ? "Restart (run once)" : "Restart";
    private static string ThemeName(PreviewOptions options) => options.Theme switch
    {
        "light" => "Light", "dark" => "Dark", _ => "Project"
    };

    private static string ViewportName(PreviewOptions options) =>
        (options.Width, options.Height) switch
        {
            (0, 0) => "Fill",
            (390, 844) => "Phone",
            (768, 1024) => "Tablet",
            (1280, 720) => "Desktop",
            _ => options.Width + " × " + options.Height
        };

    private static string ViewportDescription(PreviewOptions options)
    {
        var name = ViewportName(options);
        if (options.Viewport == "fill") return name;
        return (name.Contains("×") ? name : $"{name} · {options.Width} × {options.Height}") + " DIP";
    }

    private MenuItem Add(ItemsControl parent, string text, Action? action = null, bool selected = false,
        string? size = null)
    {
        var item = new MenuItem { Header = text, IsChecked = selected, InputGestureText = size ?? "" };
        if (action != null)
        {
            var binding = _binding;
            item.Click += (_, _) =>
            {
                if (!_disposed && binding == _binding) action();
            };
        }
        parent.Items.Add(item);
        return item;
    }

    private static void Open(object sender, Action<ItemsControl> populate)
    {
        var menu = new ContextMenu { PlacementTarget = (Button)sender, Placement = PlacementMode.Bottom };
        populate(menu);
        menu.IsOpen = true;
    }

    private void Apply(PreviewOptions options)
    {
        if (!options.IsValid() || options.Matches(Settings.Options)) return;
        Settings.Options = options;
        Surface.Client?.Configure(DisplayOptions);
        Save();
        Render();
    }

    private void Zoom(int percent)
    {
        var current = Settings.Options;
        var fit = percent == 0 && current.Viewport == "fixed";
        Apply(new PreviewOptions(current.Viewport, current.Width, current.Height, fit ? "fit" : "manual",
            fit ? current.ZoomPercent : percent, current.Theme, current.CanvasDots));
    }

    private void ZoomIn(object sender, RoutedEventArgs e) => Step(true);
    private void ZoomOut(object sender, RoutedEventArgs e) => Step(false);

    private void Step(bool increase)
    {
        if (PreviewZoom.Step(Settings.Options, _session?.EffectiveZoom, increase) is { } next) Zoom(next);
    }

    private void ZoomMenu(object sender, RoutedEventArgs e) => Open(sender, menu =>
    {
        var options = Settings.Options;
        if (options.Viewport == "fixed")
            Add(menu, "Fit", () => Zoom(0), options.ZoomMode == "fit");
        foreach (var step in PreviewZoom.Steps)
            Add(menu, step + "%", () => Zoom(step), options.ZoomMode == "manual" && options.ZoomPercent == step);
    });

    private void ViewportMenu(object sender, RoutedEventArgs e) => Open(sender, Viewports);

    private void Viewports(ItemsControl menu)
    {
        var options = Settings.Options;
        var current = ViewportName(options);
        Add(menu, "Fill", () => Apply(new PreviewOptions(theme: options.Theme, canvasDots: options.CanvasDots)), current == "Fill");
        Add(menu, "Phone", () => Fixed(390, 844), current == "Phone", "390 × 844");
        Add(menu, "Tablet", () => Fixed(768, 1024), current == "Tablet", "768 × 1024");
        Add(menu, "Desktop", () => Fixed(1280, 720), current == "Desktop", "1280 × 720");
        Add(menu, "Custom…", () =>
        {
            W.Text = (options.Width == 0 ? 640 : options.Width).ToString();
            H.Text = (options.Height == 0 ? 480 : options.Height).ToString();
            InvalidSize.Visibility = Visibility.Collapsed;
            Custom.PlacementTarget = Toolbar.Layout.Label ? ViewportButton : Toolbar.Layout.Viewport ? CompactViewport : More;
            Custom.IsOpen = true;
        }, current.Contains("×"), current.Contains("×") ? current : null);
        if (options.Viewport == "fixed")
        {
            menu.Items.Add(new Separator());
            Add(menu, "Swap width and height", () => Fixed(options.Height, options.Width));
        }
    }

    private void Fixed(int width, int height)
    {
        var current = Settings.Options;
        Apply(new PreviewOptions("fixed", width, height, current.Viewport == "fill" ? "fit" : current.ZoomMode,
            current.ZoomPercent, current.Theme, current.CanvasDots));
        Custom.IsOpen = false;
    }

    private void CustomOpened(object sender, EventArgs e)
    {
        W.Focus();
        W.SelectAll();
    }

    private void ApplySize(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(W.Text, out var width) && int.TryParse(H.Text, out var height) &&
            width is >= 64 and <= 8192 && height is >= 64 and <= 8192)
            Fixed(width, height);
        else InvalidSize.Visibility = Visibility.Visible;
    }

    private void CancelSize(object sender, RoutedEventArgs e) => Custom.IsOpen = false;

    private void CustomKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplySize(sender, e);
        else if (e.Key == Key.Escape) CancelSize(sender, e);
        else return;
        e.Handled = true;
    }

    private void LayoutMenu(object sender, RoutedEventArgs e) => Open(sender, Layouts);
    private void Layouts(ItemsControl menu)
    {
        foreach (var side in new[] { "Auto", "Right", "Bottom" })
            Add(menu, side, () =>
            {
                Settings.Side = side;
                Save();
                _margins!.Arrange();
                LayoutButton.ToolTip = LayoutDescription();
            }, Settings.Side == side);
        menu.Items.Add(new Separator());
        Add(menu, "Reset split", () => _margins!.Reset());
        Add(menu, "Code only", () => _margins!.Toggle());
    }

    private void ThemeMenu(object sender, RoutedEventArgs e) => Open(sender, Themes);
    private void Themes(ItemsControl menu)
    {
        foreach (var name in new[] { "Project", "Light", "Dark" })
            Add(menu, name, () => Decorate(name.ToLowerInvariant(), Settings.Options.CanvasDots),
                name == ThemeName(Settings.Options));
    }

    private void Decorate(string theme, bool dots)
    {
        var current = Settings.Options;
        Apply(new PreviewOptions(current.Viewport, current.Width, current.Height, current.ZoomMode,
            current.ZoomPercent, theme, dots));
    }

    private void ProjectChoices(ItemsControl menu)
    {
        foreach (var project in Projects)
            Add(menu, project.Replace("_", "__"), () => _context?.Select(project), project == Project);
    }

    private void Restart(object sender, RoutedEventArgs e) => RestartSession();

    private void RestartSession()
    {
        if (_session?.Slot is { Running: true, Closing: false, Building: false })
            _session.Start();
    }

    private void MoreMenu(object sender, RoutedEventArgs e) => Open(sender, menu =>
    {
        var layout = Toolbar.Layout;
        if (!layout.Viewport) Viewports(Add(menu, "Viewport"));
        if (!layout.Theme) Themes(Add(menu, "Theme"));
        if (!Pinned && !layout.Layout) Layouts(Add(menu, "Layout"));
        var options = Settings.Options;
        Add(menu, "Canvas dots", () => Decorate(Settings.Options.Theme, !options.CanvasDots), options.CanvasDots)
            .IsEnabled = !SystemParameters.HighContrast;
        if (Projects.Count > 1 || Projects.Count == 1 && Project == null)
            ProjectChoices(Add(menu, "Project context"));
        if (_session is not { } session) return;
        menu.Items.Add(new Separator());
        var slot = session.Slot;
        if (slot.Running && !slot.Closing)
        {
            if (!layout.Restart && !slot.Building) Add(menu, RestartTitle, RestartSession);
            Add(menu, "Stop", StopSession);
        }
        else if (_state.Pending) Add(menu, "Cancel", StopSession);
        if (slot.Permission == "unknown")
            Add(menu, "Enable for this project", () => ChangePermission("enabled"));
        else
        {
            Add(menu, "Start automatically for this project",
                () => ChangePermission(slot.Permission == "enabled" ? "manual" : "enabled"), slot.Permission == "enabled");
            Add(menu, "Revoke project permission", () => ChangePermission("unknown"));
        }
        menu.Items.Add(new Separator());
        Add(menu, "Use current view as default", () =>
            CheckSaveAsync(PreviewStore.Local.SaveAsync("defaults", Settings), _binding).FileAndForget("Akbura/Preview/Default"));
        Add(menu, "Reset view settings", () => ResetAsync().FileAndForget("Akbura/Preview/Reset"));
    });

    private async System.Threading.Tasks.Task ResetAsync()
    {
        if (_documentKey is not { } key) return;
        var binding = _binding;
        await CheckSaveAsync(PreviewStore.Local.SaveAsync(key, null), binding);
        var settings = await PreviewStore.Local.LoadAsync(key);
        if (binding != _binding) return;
        Settings = settings;
        Surface.Client?.Configure(DisplayOptions);
        if (!Pinned && settings.CodeOnly) HideInline();
        _margins?.Arrange();
        Render();
    }
}
