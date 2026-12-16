using Akbura.VisualStudio.Vsix.Preview;

namespace Akbura.Preview.Tests;

/// <summary>
/// Exercises the panel state seen by the user while the scheduler, host and
/// preferences change independently of one another.
/// </summary>
public sealed class PreviewPresentationTests
{
    [Fact]
    public void ProjectSelectionAndAnEmptyPinNeverOfferToRun()
    {
        var pin = PreviewPresentation.Create(null, null, false, null, null, "", true, 0);
        Assert.Equal("Pin an open component.", pin.Prompt);
        Assert.Empty(pin.Action);
        var selecting = PreviewPresentation.Create(null, null, false, null, null, "", false, 2);
        Assert.Equal("Choose project", selecting.Action);
        var waiting = PreviewPresentation.Create(null, null, false, null, null, "Waiting for project…", false, 0);
        Assert.Empty(waiting.Action);
        var failed = PreviewPresentation.Create(null, null, false, null, null, "Project unavailable", false, 0);
        Assert.Equal("Retry", failed.Action);
        Assert.False(failed.Live);
    }

    [Fact]
    public void ConsentQueueStartupAndRevocationHaveDistinctActions()
    {
        var scheduler = new PreviewScheduler();
        var slot = new PreviewSlot(new object(), "Project", false) { SurfaceReady = true };
        slot.Show(true, 0);
        var other = new PreviewSlot(new object(), "Project", true)
        {
            Running = true, Building = true, Visible = true, SurfaceReady = true
        };
        scheduler.Slots.AddRange([slot, other]);
        Assert.Equal("Run once", Show(slot).Action);
        Assert.True(Show(slot).ShowEnable);
        Assert.True(Show(slot).ShowCodeOnly);
        slot.Permission = "enabled";
        Assert.True(Show(slot).Pending);
        scheduler.Tick(300);
        Assert.Equal("Queued", Show(slot).Status);
        Assert.Equal("Cancel", Show(slot).Action);
        other.Building = false;
        scheduler.Tick(301);
        Assert.Equal("Building", Show(slot, "Building").Status);
        Assert.Equal("Stop", Show(slot, "Loading project").Action);
        slot.Building = false;
        Assert.True(Show(slot, "Live", true).Live);
        Assert.Empty(Show(slot, "Updating", true).Action);
        scheduler.Revoke(slot.Project);
        slot.Exited(slot.Generation);
        Assert.False(Show(slot).Live);
        Assert.True(Show(slot).ShowEnable);
        Assert.Equal(1, slot.Generation);
    }

    [Fact]
    public void CancellationOverridesAnOldQueueReasonAndTransferIsExplicit()
    {
        var slot = new PreviewSlot(new object(), "Project", true) { Permission = "enabled", Wait = "owner" };
        Assert.Equal("Show preview here", Show(slot).Action);
        Assert.False(Show(slot).ShowCodeOnly);
        slot.Request();
        Assert.Equal("Cancel", Show(slot).Action);
        slot.Wait = "limit";
        Assert.StartsWith("Preview slots in use", Show(slot).Prompt);
        Assert.True(Show(slot).Pending);
        slot.Stop(true);
        Assert.Equal("Start", Show(slot).Action);
        Assert.False(Show(slot).Pending);
    }

    [Fact]
    public void ErrorsKeepTheLastFrameAndOriginalTextWithoutInventingPositions()
    {
        const string details = "warning AK1: note\r\nC:\\Demo\\Card.akbura(5,12): error AK2: Invalid property\r\nExtra line";
        var slot = new PreviewSlot(new object(), "Project", false) { Running = true };
        var failed = Show(slot, "Error", true, details, "Save failed");
        Assert.True(failed.Live);
        Assert.False(failed.Warning);
        Assert.Equal("Last successful preview. Card.akbura(5,12): error AK2: Invalid property", failed.Summary);
        Assert.Equal(details, failed.Diagnostic);
        const string syntax = "Panel.akbura(7,1): error AKBURA_SEMANTIC_CSharpExpressionError: Invalid expression\nMore";
        var expression = Show(slot, "Error", true, syntax);
        Assert.Equal("Last successful preview. Panel.akbura(7,1): Invalid expression", expression.Summary);
        Assert.Equal(syntax, expression.Diagnostic);
        var warning = Show(slot, "Live", true, warning: "Save failed");
        Assert.True(warning.Live);
        Assert.True(warning.Warning);
        Assert.Equal("Live", warning.Status);
        Assert.Equal("Save failed", warning.Summary);
        Assert.Null(Show(slot, "Live", true).Diagnostic);
        var first = Show(slot, "Error", false, "Render failed");
        Assert.False(first.Live);
        Assert.Equal("Render failed", first.Summary);
        Assert.Equal("Stop", first.Action);
        slot.Stop(true);
        var fatal = Show(slot, "Error", false, "Project build failed.\n" + details);
        Assert.Equal("Card.akbura(5,12): error AK2: Invalid property", fatal.Summary);
        Assert.Contains("save", fatal.Prompt);
        Assert.Equal("Retry", fatal.Action);
    }

    private static PreviewPresentation Show(PreviewSlot slot, string phase = "Stopped", bool live = false,
        string? error = null, string? warning = null) =>
        PreviewPresentation.Create(slot, phase, live, error, warning, "", false, 0);
}
