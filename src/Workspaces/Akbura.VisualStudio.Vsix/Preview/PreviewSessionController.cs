using Akbura.Preview.Client;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Text;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Task = System.Threading.Tasks.Task;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Owns one buffer subscription and one generation of the shared process client.
/// All admission decisions and editor callbacks run on the UI dispatcher.
/// </summary>
internal sealed class PreviewSessionController : IDisposable
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly PreviewScheduler Scheduler = new();
    private static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private static readonly string HostPath = Path.Combine(Path.GetDirectoryName(
        typeof(PreviewSessionController).Assembly.Location)!, "PreviewHost", "Akbura.Preview.Host.dll");

    private readonly PreviewControl _panel;
    private readonly PreviewSurface _surface;
    private readonly ITextBuffer _buffer;
    private PreviewClient? _client;
    private ITextSnapshot? _sent;
    private IntPtr _parent;
    private string? _wait;
    internal readonly PreviewSlot Slot;
    internal readonly PreviewEditor Editor;
    internal bool Live { get; private set; }
    internal string Status { get; private set; } = "Stopped";
    internal string? Error { get; private set; }
    private long _measuredRevision;
    private double _scale;

    internal double? EffectiveZoom => _client != null && _measuredRevision == _client.DisplayRevision &&
        _scale > 0d ? _scale : null;

    static PreviewSessionController()
    {
        Timer.Tick += (_, _) =>
        {
            var now = Clock.ElapsedMilliseconds;
            foreach (var slot in Scheduler.Slots) slot.Observe?.Invoke();
            Scheduler.Tick(now);
            foreach (var slot in Scheduler.Slots) slot.Notify?.Invoke();
            if (Scheduler.Slots.Count == 0) Timer.Stop();
        };
    }

    internal PreviewSessionController(PreviewControl panel, PreviewSurface surface, PreviewEditor editor,
        string key, string permission, bool pinned)
    {
        _panel = panel;
        _surface = surface;
        Editor = editor;
        _buffer = editor.Document.TextBuffer;
        Slot = new PreviewSlot(_buffer, key, pinned)
        {
            Permission = permission, StartClient = Begin, StopClient = End,
            Observe = Observe, Notify = RefreshWait, Timeout = () => Fail("Preview startup timed out. Choose Retry.")
        };
        Scheduler.Slots.Add(Slot);
        _surface.SurfaceDestroyed += Destroyed;
        _buffer.Changed += Changed;
        Timer.Start();
    }

    internal static void PermissionChanged(string key, string permission)
    {
        if (permission == "unknown") Scheduler.Revoke(key);
        foreach (var slot in Scheduler.Slots)
        {
            if (slot.Project != key) continue;
            slot.Permission = permission;
            slot.NotifyPermission?.Invoke();
        }
    }

    internal void Start()
    {
        Error = null;
        Observe();
        Scheduler.Transfer(Slot);
        Status = "Loading project";
        _panel.Render();
    }

    internal void Stop(bool manual)
    {
        Slot.Stop(manual);
        Status = "Stopped";
        Error = null;
        _panel.Render();
    }

    private void RefreshWait()
    {
        if (_wait == Slot.Wait) return;
        _wait = Slot.Wait;
        _panel.Render();
    }

    private void Observe()
    {
        if (Slot.Closed) return;
        Slot.Active = Editor.View.HasAggregateFocus;
        Slot.SurfaceReady = _surface.Handle != IntPtr.Zero;
        var visible = _panel.IsVisible && _panel.Split &&
            _surface.ActualWidth > 1d && _surface.ActualHeight > 1d;
        Slot.Show(visible, Clock.ElapsedMilliseconds);
        if (_client != null && _parent != _surface.Handle)
            Slot.Stop(false);
        if (visible && _surface.Client != null && _sent != _buffer.CurrentSnapshot)
            SendSnapshot(_buffer.CurrentSnapshot);
    }

    private void Destroyed(object? sender, EventArgs e)
    {
        Slot.SurfaceReady = false;
        Slot.Stop(false);
    }

    private void Changed(object sender, TextContentChangedEventArgs e)
    {
        if (_surface.Client == null || Slot.Closing || !_panel.IsVisible) return;
        SendSnapshot(e.After);
    }

    private void SendSnapshot(ITextSnapshot snapshot)
    {
        _sent = snapshot;
        _surface.Client?.Update(snapshot.GetText);
        if (Status != "Updating")
        {
            Status = "Updating";
            _panel.Render();
        }
    }

    private void Begin()
    {
        var client = _client = new PreviewClient(HostPath);
        var generation = Slot.Generation;
        _parent = _surface.Handle;
        var snapshot = _sent = _buffer.CurrentSnapshot;
        var options = _panel.DisplayOptions;
        _measuredRevision = 0;
        _scale = 0d;
        var width = _surface.PixelWidth;
        var height = _surface.PixelHeight;
        var parent = _parent.ToInt64();
        var path = Editor.Document.FilePath;
        Status = "Building";
        Error = null;
        _panel.Render();
        client.StatusChanged += OnStatus;
        LaunchAsync().FileAndForget("Akbura/Preview/Launch");

        async Task LaunchAsync()
        {
            try
            {
                await Task.Run(() => client.Start(Editor.ProjectPath, path, snapshot.GetText(),
                    parent, width, height, options));
                if (!Current(client, generation)) return;
                _surface.Client = client;
                client.Resize(_surface.PixelWidth, _surface.PixelHeight);
                client.Configure(_panel.DisplayOptions);
                _panel.RefreshZoom();
                Observe();
            }
            catch (Exception ex)
            {
                if (Current(client, generation))
                    Fail(ex is Win32Exception ? "Install the .NET 10 SDK and retry. " + ex.Message : ex.Message);
            }
        }
    }

    private bool Current(PreviewClient client, long generation) =>
        Slot.Current(generation) && _client == client && _parent == _surface.Handle;

    private void OnStatus(object sender, PreviewStatusEventArgs reply)
    {
        var client = (PreviewClient)sender;
        var generation = Slot.Generation;
        _ = _panel.Dispatcher.InvokeAsync(() =>
        {
            if (!Current(client, generation))
                return;
            if (reply.Kind == "displayMetrics")
            {
                if (reply.DisplayRevision == client.DisplayRevision && reply.EffectiveZoom > 0d &&
                    !double.IsInfinity(reply.EffectiveZoom))
                {
                    _measuredRevision = reply.DisplayRevision;
                    _scale = reply.EffectiveZoom;
                    _panel.RefreshZoom();
                }
                return;
            }
            if (reply.Revision > 0 && reply.Revision < client.Revision) return;
            if (reply.Kind == "focusEditor")
            {
                Editor.View.VisualElement.Focus();
                return;
            }
            if (reply.Kind == "exited")
            {
                Fail(reply.Message);
                return;
            }
            if (reply.Kind == "loading")
                Status = reply.Message.StartsWith("Building", StringComparison.Ordinal) ? "Building" : "Loading project";
            else
            {
                Slot.Building = false;
                if (reply.Kind == "ready") Live = true;
                Error = reply.Kind == "error" ? reply.Message : null;
                Status = Error == null ? "Live" : "Error";
            }
            _panel.Render();
        });
    }

    private void Fail(string reason)
    {
        Slot.Stop(true);
        Status = "Error";
        Error = reason;
        _panel.Render();
    }

    private void End()
    {
        var client = _client!;
        var generation = Slot.Generation;
        _client = _surface.Client = null;
        _sent = null;
        client.StatusChanged -= OnStatus;
        Live = false;
        Status = "Stopped";
        Error = null;
        _panel.Render();
        FinishAsync().FileAndForget("Akbura/Preview/Shutdown");

        async Task FinishAsync()
        {
            await Task.Run(client.Dispose);
            await client.Completion;
            Slot.Exited(generation);
            if (!Slot.Closed) _panel.Render();
        }
    }

    public void Dispose()
    {
        if (Slot.Closed) return;
        Slot.Closed = true;
        _surface.SurfaceDestroyed -= Destroyed;
        _buffer.Changed -= Changed;
        Slot.Stop(false);
        Slot.Observe = Slot.Notify = Slot.NotifyPermission = null;
    }
}
