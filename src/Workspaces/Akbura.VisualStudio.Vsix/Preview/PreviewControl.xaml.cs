using Akbura.Preview.Client;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Shell;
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
    private bool Pinned => _margins == null;

    public PreviewControl(IServiceProvider services, PreviewMargins? margins = null)
    {
        _services = services;
        _margins = margins;
        InitializeComponent();
        Pin.Visibility = Visible(Pinned);
        CodeOnly.Visibility = Visible(!Pinned);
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
        catch (InvalidOperationException ex) { Status.Text = ex.Message; }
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
        _binding++;
        var previous = _session;
        _session = null;
        previous?.Dispose();
        _key = _documentKey = Project = null;
        _message = message;
        _storageWarning = null;
        Render();
    }

    internal void Render()
    {
        if (_disposed) return;
        var session = _session;
        var slot = session?.Slot;
        var running = slot is { Running: true, Closing: false };
        var live = session?.Live == true;
        var unknown = slot?.Permission == "unknown";
        var wait = slot?.Wait;
        var failed = session?.Error != null;
        var diagnostic = session?.Error ?? _storageWarning;
        var loading = session == null || slot!.Explicit || wait is "build" or "limit";
        Status.Text = failed ? "Error" : loading ? "Loading project" : session!.Status;
        Status.ToolTip = Project ?? _message;
        ProjectLabel.Text = Project == null ? "" : Path.GetFileName(Project);
        ProjectLabel.ToolTip = Project;
        Surface.Visibility = live ? Visibility.Visible : Visibility.Hidden;
        Placeholder.Visibility = Visible(!live);
        var transfer = wait == "owner";
        Prompt.Text = session == null ? _message :
            failed && !running ? "Preview stopped. Check the project and retry." :
            running ? failed ? "Correct the component to resume the preview." : session.Status + "…" :
            transfer ? "This component is open in another preview. Moving it here builds and runs project code." :
            wait == "build" ? "Waiting for another preview of this project to finish building…" :
            wait == "limit" ? "Two previews are running. Stop one using More → Stop in its panel." :
            unknown ? "Preview builds and runs project code." :
            slot!.Explicit ? "Starting preview…" : "Preview stopped.";
        Enable.Visibility = Visible(unknown && !running && !transfer && !slot!.Explicit);
        Run.Visibility = Visible(!running && (session != null && !slot!.Explicit || session == null && _context != null));
        Run.Content = session == null || failed ? "Retry" : transfer ? "Show preview here" : unknown ? "Run once" : "Start";
        Diagnostic.Visibility = Visible(diagnostic != null);
        var detail = diagnostic == null ? "" : Project + Environment.NewLine + diagnostic;
        if (Details.Text != detail) Details.Visibility = Visibility.Collapsed;
        Details.Text = detail;
        var summary = diagnostic ?? "";
        if (summary.StartsWith("Project build failed.", StringComparison.Ordinal))
        {
            var error = summary.IndexOf(": error", StringComparison.OrdinalIgnoreCase);
            summary = "Save a buildable Debug project, then retry. " +
                (error >= 0 ? summary.Substring(error + 2) : summary.Substring("Project build failed.".Length)).Trim();
        }
        var lineEnd = summary.IndexOf('\n');
        Reason.Text = (live && failed ? "Showing last successful preview. " : "") +
            (lineEnd < 0 ? summary : summary.Substring(0, lineEnd).TrimEnd('\r'));
        Reason.ToolTip = diagnostic;
        var options = Settings.Options;
        ZoomButton.Content = (options.ZoomMode == "fit" ? "Fit" : options.ZoomPercent + "%") + " ▾";
        ViewportButton.Content = ViewportName(options) + " ▾";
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
        if (_session == null) _context?.Refresh();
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
        Stop();
        Surface.Dispose();
    }
}
