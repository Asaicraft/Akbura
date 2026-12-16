using Microsoft.CodeAnalysis;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.LanguageServices;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Task = System.Threading.Tasks.Task;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Matches the exact editor view to a loaded C# hierarchy. Project discovery
/// uses IDE snapshots only and never evaluates an untrusted project on disk.
/// </summary>
internal sealed class PreviewContext : IDisposable
{
    private readonly PreviewControl _panel;
    private readonly VisualStudioWorkspace _workspace;
    private readonly IVsEditorAdaptersFactoryService _adapters;
    private readonly DispatcherTimer _delay = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly IDisposable _registration;
    private readonly IWpfTextView _view;
    private readonly ITextDocument _document;
    private string? _choice, _frame;
    private int _generation;
    private bool _disposed;

    internal PreviewContext(PreviewControl panel, IWpfTextView view, ITextDocument document, IComponentModel services)
    {
        _panel = panel;
        _view = view;
        _document = document;
        _adapters = services.GetService<IVsEditorAdaptersFactoryService>();
        _workspace = services.GetService<VisualStudioWorkspace>();
        _registration = _workspace.RegisterWorkspaceChangedHandler(Changed);
        _delay.Tick += (_, _) => Refresh();
        _view.Closed += Closed;
        _view.VisualElement.IsVisibleChanged += VisibilityChanged;
        _document.FileActionOccurred += Renamed;
        _delay.Start();
    }

    private void Closed(object sender, EventArgs e) => _panel.Stop();

    private void Renamed(object sender, TextDocumentFileActionEventArgs e)
    {
        if ((e.FileActionType & FileActionTypes.DocumentRenamed) == 0) return;
        _choice = null;
        _panel.Unbind();
        Refresh();
    }

    private void VisibilityChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (_view.VisualElement.IsVisible) Refresh();
    }

    private void Changed(WorkspaceChangeEventArgs e)
    {
        if (e.Kind is WorkspaceChangeKind.DocumentChanged or WorkspaceChangeKind.AdditionalDocumentChanged or
            WorkspaceChangeKind.AnalyzerConfigDocumentChanged) return;
        _ = _panel.Dispatcher.InvokeAsync(() =>
        {
            if (_disposed) return;
            if (e.Kind is WorkspaceChangeKind.SolutionRemoved or WorkspaceChangeKind.SolutionCleared ||
                (e.Kind == WorkspaceChangeKind.ProjectRemoved && e.ProjectId != null &&
                 string.Equals(e.OldSolution.GetProject(e.ProjectId)?.FilePath, _panel.Project, StringComparison.OrdinalIgnoreCase)))
            {
                _generation++;
                _panel.Unbind();
            }
            if (!_delay.IsEnabled) _delay.Start();
        });
    }

    internal void Select(string path)
    {
        _choice = path;
        _panel.Unbind();
        Refresh();
    }

    internal void Refresh()
    {
        _delay.Stop();
        if (_disposed || _view.IsClosed) return;
        ResolveAsync(++_generation).FileAndForget("Akbura/Preview/Resolve");
    }

    private async Task ResolveAsync(int generation)
    {
        await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
        if (_disposed || generation != _generation) return;
        try
        {
            var path = _document.FilePath;
            if (!PreviewSettings.Eligible(path))
            {
                _panel.Unbind();
                return;
            }
            var solution = _workspace.CurrentSolution;
            var projects = await Task.Run(() => FindProjects(solution, path));
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (_disposed || generation != _generation || _view.IsClosed || _document.FilePath != path) return;
            var frame = PreviewEditor.FindProject(_view, _adapters);
            if (frame != null && !string.Equals(frame, _frame, StringComparison.OrdinalIgnoreCase))
            {
                _frame = frame;
                _choice = null;
            }
            // Unloaded or blocked hierarchies cannot grant execution through a linked file.
            var loaded = new List<string>();
            if (Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution shell &&
                ErrorHandler.Succeeded(shell.GetProjectEnum((uint)__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION,
                    Guid.Empty, out var items)))
            {
                var item = new IVsHierarchy[1];
                while (items.Next(1, item, out var count) == VSConstants.S_OK && count == 1)
                {
                    if (item[0] is IVsProject project &&
                        ErrorHandler.Succeeded(project.GetMkDocument(VSConstants.VSITEMID_ROOT, out var file)) &&
                        projects.Remove(file)) loaded.Add(file);
                }
            }
            var selected = _choice ?? frame;
            var owner = loaded.Find(p => string.Equals(p, selected, StringComparison.OrdinalIgnoreCase));
            if (owner == null && selected == null && loaded.Count == 1) owner = loaded[0];
            _panel.Projects = loaded;
            if (owner == null)
            {
                _panel.Unbind(loaded.Count > 0 ? "Choose a project in More." :
                    "Waiting for project… Load the C# project and include this file in AdditionalFiles, then Retry.");
                return;
            }
            _panel.Bind(new PreviewEditor(_view, _document, owner), PreviewStore.Key(solution.FilePath ?? owner, owner));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or IOException)
        {
            if (!_disposed && generation == _generation) _panel.Unbind(ex.Message);
        }
    }

    private static HashSet<string> FindProjects(Solution solution, string path)
    {
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var project in solution.Projects)
        {
            if (project.Language != LanguageNames.CSharp || project.FilePath is not { } file ||
                !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var document in project.AdditionalDocuments)
            {
                if (string.Equals(document.FilePath, path, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(file);
                    break;
                }
            }
        }
        return results;
    }

    public void Dispose()
    {
        _disposed = true;
        _generation++;
        _delay.Stop();
        _registration.Dispose();
        _view.Closed -= Closed;
        _view.VisualElement.IsVisibleChanged -= VisibilityChanged;
        _document.FileActionOccurred -= Renamed;
    }
}
