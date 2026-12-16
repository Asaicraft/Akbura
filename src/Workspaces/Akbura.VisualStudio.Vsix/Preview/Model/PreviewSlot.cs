using System;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// One editor's intent and process lease. The lease survives cancellation until
/// the client reports process exit, including during a change of ownership.
/// </summary>
internal sealed class PreviewSlot(object buffer, string project, bool pinned)
{
    internal object Buffer { get; } = buffer;
    internal string Project { get; } = project;
    internal bool Pinned { get; } = pinned;
    internal string Permission = "unknown";
    internal bool Visible, SurfaceReady, Explicit, Stopped;
    internal bool Active { get; set; }
    internal bool Closed { get; set; }
    internal bool Running, Building, Closing;
    internal long VisibilityChanged, Started, Generation;
    internal string Wait = "";
    internal Action? StartClient { get; set; }
    internal Action? StopClient { get; set; }
    internal Action? Timeout { get; set; }
    internal Action? Observe { get; set; }
    internal Action? Notify { get; set; }
    internal Action? NotifyPermission { get; set; }

    internal bool SameDocument(PreviewSlot other) =>
        Buffer == other.Buffer && Project == other.Project;

    internal bool WantsStart(long now) => !Closed && !Stopped && !Running &&
        Visible && SurfaceReady && (Explicit ||
        (!Pinned && Permission == "enabled" && now - VisibilityChanged >= 300));

    internal bool Current(long generation) =>
        Running && !Closed && !Closing && Generation == generation;

    internal void Show(bool visible, long now)
    {
        if (Visible == visible) return;
        Visible = visible;
        VisibilityChanged = now;
        if (!visible && !Running) Explicit = false;
    }

    internal void Request()
    {
        Stopped = false;
        Explicit = true;
        if (Running) Cancel();
    }

    internal void Stop(bool manual)
    {
        Explicit = false;
        Stopped |= manual;
        Cancel();
    }

    private void Cancel()
    {
        if (!Running || Closing) return;
        Closing = true;
        StopClient?.Invoke();
    }

    internal void Exited(long generation)
    {
        if (Generation != generation) return;
        Running = Building = Closing = false;
    }
}
