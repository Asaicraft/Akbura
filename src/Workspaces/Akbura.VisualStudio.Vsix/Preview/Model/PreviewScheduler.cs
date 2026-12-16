using System.Collections.Generic;

namespace Akbura.VisualStudio.Vsix.Preview;

/// <summary>
/// Dispatcher-owned admission queue shared by pinned and inline views. Time is
/// monotonic milliseconds supplied by the caller, including in deterministic tests.
/// </summary>
internal sealed class PreviewScheduler
{
    internal readonly List<PreviewSlot> Slots = new();

    internal void Revoke(string project)
    {
        foreach (var slot in Slots)
        {
            if (slot.Project != project) continue;
            slot.Permission = "unknown";
            slot.Stop(false);
        }
    }

    internal void Transfer(PreviewSlot target)
    {
        foreach (var owner in Slots)
            if (owner != target && owner.SameDocument(target) && owner.Running)
                owner.Stop(false);
        target.Request();
    }

    internal void Tick(long now)
    {
        Slots.RemoveAll(static slot => slot.Closed && !slot.Running);
        foreach (var slot in Slots)
        {
            slot.Wait = "";
            if (slot.Closing || !slot.Running) continue;
            if (slot.Closed || !slot.SurfaceReady ||
                (!slot.Visible && now - slot.VisibilityChanged >= 30000))
                slot.Stop(false);
            else if (slot.Building && now - slot.Started >= 240000)
            {
                slot.Stop(true);
                slot.Timeout?.Invoke();
            }
        }

        // A requested transfer wins before the previous owner can reclaim its lease.
        for (var priority = 0; priority < 3; priority++)
        {
            foreach (var slot in Slots)
            {
                if ((slot.Explicit ? 0 : slot.Active ? 1 : 2) != priority ||
                    slot.Closed || slot.Running || slot.Stopped || !slot.Visible)
                    continue;
                var used = 0;
                PreviewSlot? oldest = null;
                var busy = false;
                var owned = false;
                foreach (var other in Slots)
                {
                    if (!other.Running) continue;
                    used++;
                    if (other.SameDocument(slot)) owned = true;
                    if (other.Project == slot.Project && other.Building) busy = true;
                    if (!other.Visible && !other.Pinned &&
                        (oldest == null || oldest.VisibilityChanged > other.VisibilityChanged))
                        oldest = other;
                }
                if (owned)
                {
                    slot.Wait = "owner";
                    continue;
                }
                if (!slot.WantsStart(now)) continue;
                if (busy)
                {
                    slot.Wait = "build";
                    continue;
                }
                if (used >= 2)
                {
                    slot.Wait = "limit";
                    oldest?.Stop(false);
                    continue;
                }
                slot.Running = slot.Building = true;
                slot.Started = now;
                slot.Explicit = false;
                slot.Generation++;
                slot.StartClient?.Invoke();
            }
        }
    }
}
