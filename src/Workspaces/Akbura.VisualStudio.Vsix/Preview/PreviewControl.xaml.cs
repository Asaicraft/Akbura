using Akbura.Preview.Client;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Imaging;
using System.Windows.Automation;
using System.Windows.Media;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Task = System.Threading.Tasks.Task;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Presents the shared inline and pinned UI. Project resolution, display preferences
/// and permission to execute code have separate lifetimes.
/// </summary>
internal sealed partial class PreviewControl : UserControl, IDisposable
{
    private readonly IServiceProvider _services;
    private readonly PreviewMargins? _margins;
    private PreviewContext? _context;
    private PreviewSessionController? _session;
    private string? _key, _documentKey;
    private string _message = "Waiting for project…";
    private int _binding;
    private bool _disposed;
    private bool _stopped;
    private string? _storageWarning;
    private static int _permissionsRevision;
    internal string? Project { get; private set; }
    internal List<string> Projects { get; set; } = new();
    internal PreviewSettings Settings { get; private set; } = new();
    internal bool Split { get; set; } = true;
    private PreviewPresentation _state;
    private bool _right;
    private string _shellTheme = "system";
    private bool Pinned => _margins == null;

    public PreviewControl(IServiceProvider services, PreviewMargins? margins = null)
    {
        _services = services;
        _margins = margins;
        InitializeComponent();
        Toolbar.Owner = this;
        Pin.Visibility = Visible(Pinned);
        LayoutButton.Visibility = Visible(!Pinned);
        SizeChanged += (_, e) => Details.MaxHeight = Math.Min(144d, e.NewSize.Height * .28d);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        if (Pinned) _message = "Pin an open Akbura component to preview it here.";
        Render();
    }

    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    internal void Connect(IWpfTextView view, ITextDocument document)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_services.GetService(typeof(SComponentModel)) is not IComponentModel services)
            throw new InvalidOperationException("Visual Studio editor services are unavailable.");
        _context = new PreviewContext(this, view, document, services);
    }

    private void PinFile(object sender, RoutedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        try
        {
            var view = PreviewEditor.ActiveView(_services);
            if (_services.GetService(typeof(SComponentModel)) is not IComponentModel services) return;
            if (!services.GetService<ITextDocumentFactoryService>().TryGetTextDocument(
                view.TextDataModel.DocumentBuffer, out var document)) return;
            Stop();
            Connect(view, document);
        }
        catch (InvalidOperationException ex)
        {
            _storageWarning = ex.Message;
            Render();
        }
    }

    internal void Bind(PreviewEditor editor, string key)
    {
        var documentKey = PreviewStore.DocumentKey(key, editor.Document.FilePath);
        if (_documentKey == documentKey) return;
        Unbind();
        Project = editor.ProjectPath;
        _key = key;
        _documentKey = documentKey;
        LoadAsync(editor, key, documentKey, _binding).FileAndForget("Akbura/Preview/Preferences");
    }

    private async Task LoadAsync(PreviewEditor editor, string key, string documentKey, int binding)
    {
        var settings = await PreviewStore.Local.LoadAsync(documentKey);
        string permission;
        int revision;
        do
        {
            revision = _permissionsRevision;
            permission = await PreviewStore.Local.PermissionAsync(key);
        }
        while (revision != _permissionsRevision && binding == _binding);
        if (_disposed || binding != _binding || editor.View.IsClosed) return;
        Settings = settings;
        _margins?.Arrange();
        _session = new PreviewSessionController(this, Surface, editor, key, permission, Pinned);
        _session.Slot.Stopped = _stopped;
        _session.Slot.NotifyPermission = Render;
        Render();
    }

    internal void Unbind(string message = "Waiting for project…")
    {
        Custom.IsOpen = false;
        _binding++;
        var previous = _session;
        _session = null;
        previous?.Dispose();
        _key = _documentKey = Project = null;
        _message = message;
        _storageWarning = null;
        Render();
    }

    internal PreviewOptions DisplayOptions
    {
        get
        {
            var options = Settings.Options;
            return new PreviewOptions(options.Viewport, options.Width, options.Height, options.ZoomMode,
                options.ZoomPercent, options.Theme, options.CanvasDots, _shellTheme);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged += SystemChanged;
        UpdatePalette();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= SystemChanged;
        Custom.IsOpen = false;
    }

    private void SystemChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) UpdatePalette();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == BackgroundProperty && IsLoaded && !_disposed) UpdatePalette();
    }

    private void UpdatePalette()
    {
        var theme = SystemParameters.HighContrast ? "highContrast" :
            Background is SolidColorBrush brush ? brush.Color.R * 299 + brush.Color.G * 587 + brush.Color.B * 114
                < 128000 ? "dark" : "light" : "system";
        if (_shellTheme == theme) return;
        _shellTheme = theme;
        Surface.Client?.Configure(DisplayOptions);
        Render();
    }

    internal void SetLayoutSide(bool right)
    {
        _right = right;
        LayoutIcon.Moniker = right ? KnownMonikers.SplitScreenVertically : KnownMonikers.SplitScreenHorizontally;
        LayoutButton.ToolTip = LayoutDescription();
    }

    private string LayoutDescription() => Settings.Side == "Auto"
        ? _right ? "Layout · Auto (Right)" : "Layout · Auto (Bottom)"
        : "Layout · " + Settings.Side;

    internal void Render()
    {
        if (_disposed) return;
        var session = _session;
        var state = _state = PreviewPresentation.Create(session?.Slot, session?.Status, session?.Live == true,
            session?.Error, _storageWarning, _message, Pinned && _context == null, Project == null ? Projects.Count : 0);
        Status.Text = state.Status;
        StatusArea.ToolTip = Project == null ? state.Status : state.Status + Environment.NewLine + Project;
        Indicator.Fill = _shellTheme == "highContrast" ? SystemColors.WindowTextBrush : state.Status switch
        {
            "Live" => _shellTheme == "light" ? Brushes.SeaGreen : Brushes.MediumAquamarine,
            "Error" => _shellTheme == "light" ? Brushes.Firebrick : Brushes.Salmon,
            "Updating" or "Building" or "Loading project" or "Starting" => _shellTheme == "light" ?
                Brushes.RoyalBlue : Brushes.LightSkyBlue,
            _ => Foreground
        };
        ProjectLabel.Text = Project == null ? "" : Path.GetFileName(Project);
        ProjectLabel.ToolTip = Project;
        ProjectLabel.Visibility = Visible(Project != null);
        Surface.Visibility = state.Live ? Visibility.Visible : Visibility.Hidden;
        Placeholder.Visibility = Visible(!state.Live);
        Prompt.Text = state.Prompt;
        Enable.Visibility = Visible(state.ShowEnable);
        Run.Visibility = Visible(state.Action.Length > 0);
        Run.Content = state.Action;
        CodeOnly.Visibility = Visible(!Pinned && state.ShowCodeOnly);
        Diagnostic.Visibility = Visible(state.Diagnostic != null);
        DiagnosticIcon.Moniker = state.Warning ? KnownMonikers.StatusWarning : KnownMonikers.StatusError;
        if (Details.Text != state.Diagnostic)
        {
            Details.Visibility = Visibility.Collapsed;
            Details.Text = state.Diagnostic ?? "";
        }
        Reason.Text = state.Summary;
        Reason.ToolTip = state.Diagnostic;
        var options = Settings.Options;
        ViewportText.Text = ViewportName(options);
        var viewport = "Viewport · " + ViewportDescription(options);
        CompactViewport.ToolTip = ViewportButton.ToolTip = viewport;
        AutomationProperties.SetName(CompactViewport, viewport);
        AutomationProperties.SetName(ViewportButton, viewport);
        ThemeButton.ToolTip = "Component theme · " + ThemeName(options);
        LayoutButton.ToolTip = LayoutDescription();
        RestartButton.Visibility = session?.Slot is { Running: true, Closing: false, Building: false } ?
            RestartButton.Visibility == Visibility.Collapsed ? Visibility.Hidden : RestartButton.Visibility :
            Visibility.Collapsed;
        RestartButton.ToolTip = RestartTitle;
        AutomationProperties.SetName(RestartButton, RestartTitle);
        RefreshZoom();
    }

    internal void RefreshZoom()
    {
        var options = Settings.Options;
        var scale = _session?.EffectiveZoom;
        var fit = options.ZoomMode == "fit";
        ZoomText.Text = fit ? "Fit" : options.ZoomPercent + "%";
        var measured = fit && scale.HasValue ? $" ({scale.Value * 100d:0.##}%)" : "";
        var description = "Zoom · " + ZoomText.Text + measured + Environment.NewLine + ViewportDescription(options);
        ZoomButton.ToolTip = description;
        AutomationProperties.SetName(ZoomButton, description);
        Minus.IsEnabled = PreviewZoom.Step(options, scale, false).HasValue;
        Plus.IsEnabled = PreviewZoom.Step(options, scale, true).HasValue;
    }

    private void ChangePermission(string permission)
    {
        if (_key == null || _session == null) return;
        var key = _key;
        _permissionsRevision++;
        PreviewSessionController.PermissionChanged(key, permission);
        CheckSaveAsync(PreviewStore.Local.GrantAsync(key, permission), _binding).FileAndForget("Akbura/Preview/Grant");
        if (permission == "enabled") StartIfStopped();
    }

    private void StartIfStopped()
    {
        _stopped = false;
        if (_session?.Slot is not { Running: true, Closing: false }) _session?.Start();
    }

    private void EnableProject(object sender, RoutedEventArgs e) => ChangePermission("enabled");
    private void Start(object sender, RoutedEventArgs e)
    {
        if (_state.Action is "Cancel" or "Stop") StopSession();
        else if (_state.Action == "Choose project") Open(sender, ProjectChoices);
        else if (_session == null) _context?.Refresh();
        else StartIfStopped();
    }

    private void StopSession()
    {
        _stopped = true;
        _session?.Stop(true);
    }

    internal void HideInline() => _session?.Stop(false);
    private void Hide(object sender, RoutedEventArgs e) => _margins?.Toggle();
    private void ShowDetails(object sender, RoutedEventArgs e) =>
        Details.Visibility = Visible(Details.Visibility != Visibility.Visible);

    private void CopyMessage(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Details.Text); }
        catch (System.Runtime.InteropServices.COMException) { Details.Visibility = Visibility.Visible; }
    }

    internal void Save()
    {
        if (_documentKey != null)
            CheckSaveAsync(PreviewStore.Local.SaveAsync(_documentKey, Settings), _binding).FileAndForget("Akbura/Preview/Save");
    }

    private async Task CheckSaveAsync(System.Threading.Tasks.Task<bool> save, int binding)
    {
        if (!await save && binding == _binding)
        {
            _storageWarning = "Could not save preview preferences. Check access to LocalAppData.";
            Render();
        }
    }

    public void Stop()
    {
        _context?.Dispose();
        _context = null;
        Projects.Clear();
        _stopped = false;
        Unbind("Pin an open Akbura component to preview it here.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemParameters.StaticPropertyChanged -= SystemChanged;
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        Stop();
        Surface.Dispose();
    }
}
