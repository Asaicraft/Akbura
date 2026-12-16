using Akbura.Preview.Client;
using Akbura.VisualStudio.Vsix.Preview;

namespace Akbura.Preview.Tests;

/// <summary>
/// Drives the production ownership and visibility policy with a virtual clock
/// and explicit process completion, independently of Visual Studio.
/// </summary>
public sealed class PreviewPolicyTests
{
    [Fact]
    public void RestoredTabsWaitForConsentVisibilityAndHandle()
    {
        var scheduler = new PreviewScheduler();
        var starts = 0;
        for (var i = 0; i < 20; i++)
            scheduler.Slots.Add(new PreviewSlot(new object(), "Project", false) { StartClient = () => starts++ });
        var active = scheduler.Slots[2];
        active.Show(true, 0);
        active.SurfaceReady = true;
        scheduler.Tick(500);
        Assert.Equal(0, starts);
        active.SurfaceReady = false;
        foreach (var slot in scheduler.Slots) slot.Permission = "enabled";
        scheduler.Tick(600);
        Assert.Equal(0, starts);
        active.SurfaceReady = true;
        scheduler.Tick(650);
        scheduler.Tick(700);
        Assert.Equal(1, starts);
        active.Stop(true);
        active.Show(false, 710);
        active.Exited(active.Generation);
        active.Show(true, 720);
        scheduler.Tick(2000);
        Assert.Equal(1, starts);
        active.Request();
        scheduler.Tick(2001);
        active.Exited(1);
        Assert.True(active.Current(2));
        scheduler.Revoke("Project");
        Assert.False(active.Current(2));
        Assert.All(scheduler.Slots, s => Assert.Equal("unknown", s.Permission));
    }

    [Fact]
    public void FastSwitchesCoalesceAndWarmTabsRetainTheirProcess()
    {
        var scheduler = new PreviewScheduler();
        var a = Add(scheduler);
        var b = Add(scheduler);
        var c = Add(scheduler);
        a.Show(true, 0);
        scheduler.Tick(100);
        a.Show(false, 100);
        b.Show(true, 100);
        scheduler.Tick(200);
        b.Show(false, 200);
        c.Show(true, 200);
        scheduler.Tick(500);
        Assert.True(c.Running);
        Assert.False(a.Running || b.Running);
        a.Show(true, 500);
        scheduler.Tick(900);
        Assert.Equal("build", a.Wait);
        c.Building = false;
        scheduler.Tick(901);
        a.Building = false;
        c.Show(false, 902);
        a.Show(false, 903);
        b.Show(true, 904);
        scheduler.Tick(1204);
        Assert.True(c.Closing);
        Assert.False(b.Running);
        c.Exited(1);
        scheduler.Tick(1205);
        Assert.True(b.Running);
        b.Show(false, 1210);
        a.Show(true, 1211);
        scheduler.Tick(1600);
        Assert.True(a.Current(1));
        scheduler.Tick(32000);
        Assert.True(b.Closing);
    }

    [Fact]
    public void ReturningToAWarmDocumentStartsOnlyTwoHostsAcrossThreeSelections()
    {
        var scheduler = new PreviewScheduler();
        var a = Add(scheduler);
        var b = Add(scheduler);
        var starts = 0;
        a.StartClient = b.StartClient = () => starts++;
        a.Show(true, 0);
        scheduler.Tick(300);
        a.Building = false;
        a.Show(false, 400);
        b.Show(true, 400);
        scheduler.Tick(700);
        b.Building = false;
        b.Show(false, 800);
        a.Show(true, 800);
        scheduler.Tick(1100);
        Assert.Equal(2, starts);
        Assert.True(a.Current(1));
        Assert.True(b.Current(1));
        Assert.False(a.Building || b.Building);
    }

    [Fact]
    public void RunOnceAndPinnedTransfersNeverDuplicateALease()
    {
        var scheduler = new PreviewScheduler();
        var buffer = new object();
        var a = new PreviewSlot(buffer, "A", false) { SurfaceReady = true };
        var pin = new PreviewSlot(buffer, "A", true) { SurfaceReady = true };
        var linked = new PreviewSlot(buffer, "B", false) { SurfaceReady = true };
        scheduler.Slots.AddRange([a, pin, linked]);
        foreach (var slot in scheduler.Slots) slot.Show(true, 0);
        a.Request();
        scheduler.Tick(1);
        scheduler.Tick(900);
        Assert.Equal("owner", pin.Wait);
        Assert.False(linked.Running);
        scheduler.Transfer(pin);
        scheduler.Tick(901);
        Assert.False(pin.Running);
        a.Exited(1);
        scheduler.Tick(902);
        Assert.True(pin.Running);
        pin.Stop(false);
        pin.Exited(1);
        scheduler.Tick(1300);
        Assert.False(a.Running || pin.Running || linked.Running);
        a.Request();
        a.Stop(true);
        scheduler.Tick(1400);
        Assert.False(a.Running);
    }

    private static PreviewSlot Add(PreviewScheduler scheduler)
    {
        var slot = new PreviewSlot(new object(), "Project", false) { SurfaceReady = true, Permission = "enabled" };
        scheduler.Slots.Add(slot);
        return slot;
    }

    [Fact]
    public async Task DocumentPreferencesAreIndependentOfProjectConsent()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PreviewStore(root.FullName);
            var project = PreviewStore.Key(root.FullName, Path.Combine(root.FullName, "Demo.csproj"));
            var other = PreviewStore.Key(root.FullName, Path.Combine(root.FullName, "Other.csproj"));
            var file = PreviewStore.DocumentKey(project, Path.Combine(root.FullName, "Demo.akbura"));
            Assert.True(await store.GrantAsync(project, "enabled"));
            var defaults = new PreviewSettings { Side = "Bottom", Options = new PreviewOptions(theme: "dark") };
            Assert.True(await store.SaveAsync("defaults", defaults));
            Assert.True(await store.SaveAsync(file, new PreviewSettings { CodeOnly = true }));
            Assert.True((await store.LoadAsync(file)).CodeOnly);
            Assert.True(await store.SaveAsync(file, null));
            Assert.Equal("dark", (await store.LoadAsync(file)).Options.Theme);
            Assert.Equal("enabled", await store.PermissionAsync(project));
            Assert.Equal("unknown", await store.PermissionAsync(other));
            foreach (var path in Directory.GetFiles(root.FullName)) File.WriteAllText(path, "invalid");
            Assert.Equal("unknown", await store.PermissionAsync(project));
            Assert.Equal("Auto", (await store.LoadAsync(file)).Side);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void LayoutUsesTheWholeHostAndPreservesPreferences()
    {
        var settings = new PreviewSettings();
        Assert.True(PreviewSettings.Eligible(@"C:\Demo\Component.AKBURA"));
        Assert.False(PreviewSettings.Eligible(@"C:\Demo\GlobalUsings.akbura"));
        Assert.False(PreviewSettings.Eligible(@"C:\Demo\Style.akcss"));
        Assert.False(PreviewSettings.Eligible("untitled:Untitled.akbura"));
        Assert.Equal("Right", settings.Layout(1100, 800, null));
        Assert.Equal("Right", settings.Layout(950, 800, "Right"));
        Assert.Equal("Bottom", settings.Layout(950, 800, "Bottom"));
        Assert.Equal("Bottom", settings.Layout(920, 800, "Right"));
        settings.Side = "Right";
        Assert.Equal("Bottom", settings.Layout(450, 600, null));
        Assert.Equal("Hidden", settings.Layout(450, 250, null));
        Assert.Equal("Right", settings.Layout(800, 600, null));
        Assert.Equal(440d, PreviewSettings.Clamp(true, 800, 600));
        settings.CodeOnly = true;
        Assert.Equal("Hidden", settings.Layout(1400, 800, null));
    }
}
