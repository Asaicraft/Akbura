using Akbura.Preview.Client;
using Microsoft.VisualStudio.Shell;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Creates small contextual menus on demand so overflow commands stay reachable
/// in a narrow margin without wrapping the toolbar.
/// </summary>
internal sealed partial class PreviewControl
{
    private static readonly int[] ZoomSteps = [25, 50, 75, 100, 125, 150, 200, 300, 400];

    private static string ViewportName(PreviewOptions options) =>
        (options.Width, options.Height) switch
        {
            (0, 0) => "Fill",
            (390, 844) => "Phone",
            (768, 1024) => "Tablet",
            (1280, 720) => "Desktop",
            _ => options.Width + "×" + options.Height
        };

    private void ResizeToolbar(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width - (Pinned ? 65d : 0d);
        Minus.Visibility = Plus.Visibility = Visible(width >= 415d);
        LayoutButton.Visibility = Visible(!Pinned && width >= 375d);
        ViewportButton.Visibility = Visible(width >= 288d);
    }

    private static MenuItem Add(ItemsControl parent, string text, Action? action = null, bool selected = false)
    {
        var item = new MenuItem { Header = text, IsChecked = selected };
        if (action != null) item.Click += (_, _) => action();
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
        Surface.Client?.Configure(options);
        Save();
        Render();
    }

    private void Zoom(int percent)
    {
        var current = Settings.Options;
        var fit = percent == 0 && current.Viewport == "fixed";
        Apply(new PreviewOptions(current.Viewport, current.Width, current.Height, fit ? "fit" : "manual",
            percent == 0 ? 100 : percent, current.Theme));
    }

    private void ZoomIn(object sender, RoutedEventArgs e)
    {
        foreach (var step in ZoomSteps)
            if (step > Settings.Options.ZoomPercent) { Zoom(step); return; }
    }

    private void ZoomOut(object sender, RoutedEventArgs e)
    {
        for (var i = ZoomSteps.Length - 1; i >= 0; i--)
            if (ZoomSteps[i] < Settings.Options.ZoomPercent) { Zoom(ZoomSteps[i]); return; }
    }

    private void ZoomMenu(object sender, RoutedEventArgs e) => Open(sender, menu =>
    {
        var options = Settings.Options;
        Add(menu, "Fit", () => Zoom(0), options.ZoomMode == "fit");
        foreach (var step in ZoomSteps)
            Add(menu, step + "%", () => Zoom(step), options.ZoomMode == "manual" && options.ZoomPercent == step);
        Add(menu, "Reset to 100%", () => Zoom(100));
    });

    private void ViewportMenu(object sender, RoutedEventArgs e) => Open(sender, Viewports);

    private void Viewports(ItemsControl menu)
    {
        var options = Settings.Options;
        var current = ViewportName(options);
        Add(menu, "Fill", () => Apply(new PreviewOptions(theme: options.Theme)), current == "Fill");
        Add(menu, "Phone 390 × 844", () => Fixed(390, 844), current == "Phone");
        Add(menu, "Tablet 768 × 1024", () => Fixed(768, 1024), current == "Tablet");
        Add(menu, "Desktop 1280 × 720", () => Fixed(1280, 720), current == "Desktop");
        Add(menu, "Custom…", () =>
        {
            W.Text = (options.Width == 0 ? 640 : options.Width).ToString();
            H.Text = (options.Height == 0 ? 480 : options.Height).ToString();
            Custom.Visibility = Visibility.Visible;
            InvalidSize.Visibility = Visibility.Collapsed;
            W.Focus();
        });
        if (options.Viewport == "fixed") Add(menu, "Swap width and height", () => Fixed(options.Height, options.Width));
    }

    private void Fixed(int width, int height)
    {
        var current = Settings.Options;
        Apply(new PreviewOptions("fixed", width, height, current.Viewport == "fill" ? "fit" : current.ZoomMode,
            current.ZoomPercent, current.Theme));
        Custom.Visibility = Visibility.Collapsed;
    }

    private void ApplySize(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(W.Text, out var width) && int.TryParse(H.Text, out var height) &&
            width is >= 64 and <= 8192 && height is >= 64 and <= 8192)
            Fixed(width, height);
        else InvalidSize.Visibility = Visibility.Visible;
    }

    private void CancelSize(object sender, RoutedEventArgs e) => Custom.Visibility = Visibility.Collapsed;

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
            }, Settings.Side == side);
        Add(menu, "Reset split", () => _margins!.Reset());
        Add(menu, "Code only", () => _margins!.Toggle());
    }

    private void MoreMenu(object sender, RoutedEventArgs e) => Open(sender, menu =>
    {
        if (!ViewportButton.IsVisible) Viewports(Add(menu, "Viewport"));
        if (!Pinned && !LayoutButton.IsVisible) Layouts(Add(menu, "Layout"));
        var themes = Add(menu, "Theme");
        var options = Settings.Options;
        foreach (var name in new[] { "Project", "Light", "Dark" })
        {
            var theme = name.ToLowerInvariant();
            Add(themes, name, () => Apply(new PreviewOptions(options.Viewport, options.Width, options.Height,
                options.ZoomMode, options.ZoomPercent, theme)), options.Theme == theme);
        }
        if (Projects.Count > 1 || Projects.Count == 1 && Project == null)
        {
            var projects = Add(menu, "Project context");
            foreach (var project in Projects)
                Add(projects, project.Replace("_", "__"), () => _context?.Select(project), project == Project);
        }
        if (_session is not { } session) return;
        menu.Items.Add(new Separator());
        var slot = session.Slot;
        if (slot.Running || slot.Explicit)
        {
            Add(menu, "Stop", StopSession);
            Add(menu, slot.Permission == "unknown" ? "Restart (run once)" : "Restart", session.Start);
        }
        else Add(menu, slot.Permission == "unknown" ? "Run once" : "Start", StartIfStopped);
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
        Surface.Client?.Configure(settings.Options);
        if (!Pinned && settings.CodeOnly) HideInline();
        _margins?.Arrange();
        Render();
    }
}
