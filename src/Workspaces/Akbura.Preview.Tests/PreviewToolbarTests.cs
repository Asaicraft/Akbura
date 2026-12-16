using Akbura.Preview.Client;
using Akbura.VisualStudio.Vsix.Preview;

namespace Akbura.Preview.Tests;

/// <summary>
/// Supplies measured command widths to the same overflow model used by the VS adapter.
/// </summary>
public sealed class PreviewToolbarTests
{
    [Theory]
    [InlineData(300, false, false, false, false)]
    [InlineData(340, true, false, false, false)]
    [InlineData(410, true, true, false, false)]
    [InlineData(520, true, true, true, true)]
    [InlineData(720, true, true, true, true)]
    public void CommandsFitInPriorityOrder(int width, bool label, bool theme, bool steps, bool restart)
    {
        var layout = Layout(width);
        Assert.True(layout.Viewport && layout.Layout && layout.ShowViewSeparator);
        Assert.Equal(label, layout.Label);
        Assert.Equal(theme, layout.Theme);
        Assert.Equal(steps, layout.Steps);
        Assert.Equal(restart, layout.Restart);
    }

    [Fact]
    public void LongCustomLabelAndPinnedModeRespectMeasuredWidths()
    {
        var compact = Layout(340, viewport: 140d);
        Assert.True(compact.Viewport);
        Assert.False(compact.Label);
        Assert.False(compact.Theme);
        var pin = Layout(300, pin: 78d);
        Assert.False(pin.Layout || pin.Viewport || pin.Theme || pin.ShowViewSeparator);
        var wide = Layout(720, viewport: 140d, pin: 78d);
        Assert.True(wide.Viewport && wide.Label && wide.Restart && wide.ShowViewSeparator);
        Assert.False(wide.Layout);
    }

    private static PreviewToolbarLayout Layout(double width, double viewport = 74d, double pin = 0d)
    {
        // Side padding, status, zoom picker, More and the optional Pin file command.
        var available = width - 16d - 92d - 68d - 28d - pin;
        return new PreviewToolbarLayout(available, pin > 0d ? 0d : 28d, 28d, viewport, 28d, 56d, 28d, 13d);
    }

    [Theory]
    [InlineData(.48d, 25, 50)]
    [InlineData(.5d, 25, 75)]
    [InlineData(.499999999d, 25, 75)]
    [InlineData(1.76d, 150, 200)]
    [InlineData(.1d, null, 25)]
    [InlineData(5d, 400, null)]
    [InlineData(null, null, null)]
    public void FitStepsFromMeasuredScale(double? scale, int? previous, int? next)
    {
        var fit = new PreviewOptions("fixed", 1280, 720, "fit");
        Assert.Equal(previous, PreviewZoom.Step(fit, scale, false));
        Assert.Equal(next, PreviewZoom.Step(fit, scale, true));
        Assert.Equal(75, PreviewZoom.Step(PreviewOptions.Default, scale, false));
        Assert.Equal(125, PreviewZoom.Step(PreviewOptions.Default, scale, true));
    }

    [Fact]
    public async Task DotsAreOptionalInVersionOneAndDoNotPersistTheIdeTheme()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PreviewStore(directory.FullName);
            var settings = new PreviewSettings { Options = new PreviewOptions(theme: "light", canvasDots: true, shellTheme: "dark") };
            Assert.True(await store.SaveAsync("first", settings));
            var loaded = await store.LoadAsync("first");
            Assert.True(loaded.Options.CanvasDots);
            Assert.Equal("system", loaded.Options.ShellTheme);
            var path = Assert.Single(directory.GetFiles("*.xml")).FullName;
            File.WriteAllText(path, File.ReadAllText(path).Replace(" canvasDots=\"true\"", ""));
            var legacy = await store.LoadAsync("first");
            Assert.False(legacy.Options.CanvasDots);
            Assert.Equal("light", legacy.Options.Theme);
        }
        finally { directory.Delete(true); }
    }
}
