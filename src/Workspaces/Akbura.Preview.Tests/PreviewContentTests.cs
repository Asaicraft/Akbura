using Akbura.Preview.Host;
using Akbura.Preview.Client;
using Avalonia.Styling;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;

namespace Akbura.Preview.Tests;

/// <summary>
/// Verifies the live editor against Avalonia's headless dispatcher and the real Akbura runtime.
/// </summary>
public sealed class PreviewContentTests(PreviewDispatcher fixture) : IClassFixture<PreviewDispatcher>
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions());

    [Fact]
    public Task DisplayPacketsCoalesceBeforeTheFirstFrameAndResetToDefaults() => Run(content =>
    {
        var pending = new PendingDisplay();
        Assert.True(pending.Accept(PreviewMessage.Decode("""{"kind":"open","revision":1}""")));
        Assert.Same(PreviewOptions.Default, pending.Options);
        Assert.True(pending.Accept(PreviewMessage.Decode("""{"kind":"configure","options":{"theme":"dark"}}""")));
        Assert.True(pending.Accept(PreviewMessage.Decode("""{"kind":"focus"}""")));
        Assert.True(pending.Accept(PreviewMessage.Decode("""{"kind":"resize","width":400,"height":300}""")));
        var packet = new PreviewMessage
        {
            Kind = "configure", Options = new PreviewOptions("fixed", 390, 844, "manual", 150, "light")
        };
        Assert.True(pending.Accept(PreviewMessage.Decode(packet.Encode())));
        Assert.False(pending.Accept(PreviewMessage.Decode("""{"kind":"configure","options":{"zoomPercent":-5}}""")));
        Assert.False(pending.Accept(PreviewMessage.Decode("""{"kind":"update","revision":2}""")));
        Assert.True(pending.Focus);
        Assert.Equal(400, pending.Size!.Width);
        var sample = new PreviewSample();
        content.Configure(pending.Options!);
        content.Show(sample);
        content.UpdateLayout();
        var canvas = content.GetVisualDescendants().OfType<PreviewCanvas>().Single();
        Assert.Equal(1.5d, canvas.Zoom);
        Assert.Equal(ThemeVariant.Light, sample.ActualThemeVariant);
        Assert.Equal(new Size(390, 844), sample.Bounds.Size);
        packet.Options = PreviewOptions.Default;
        Assert.True(pending.Accept(PreviewMessage.Decode(packet.Encode())));
        content.Configure(pending.Options!);
        content.UpdateLayout();
        Assert.Equal(1d, canvas.Zoom);
        Assert.Equal(canvas.Bounds.Size, sample.Bounds.Size);
        Assert.Equal(content.ActualThemeVariant, sample.ActualThemeVariant);
    });

    [Fact]
    public Task ViewportAndThemeChangesPreserveTheLiveControlAndInspector() => Run(content =>
    {
        var sample = new PreviewSample();
        content.Width = 640;
        content.Height = 480;
        content.Show(sample);
        content.UpdateLayout();
        var canvas = content.GetVisualDescendants().OfType<PreviewCanvas>().Single();
        var inspector = content.GetVisualDescendants().OfType<PreviewInspector>().Single();
        Click(content, "State");
        sample.Count.Value = 9;
        var count = Input<TextBox>(content, "State Count");
        Assert.Equal("9", count.Text);
        content.Configure(new PreviewOptions("fixed", 1280, 720, "fit", theme: "dark"));
        content.UpdateLayout();
        Assert.Equal(ThemeVariant.Dark, sample.ActualThemeVariant);
        Assert.Equal(new Size(1280, 720), sample.Bounds.Size);
        Assert.True(canvas.Zoom < .5d);
        Assert.DoesNotContain(canvas, count.GetVisualAncestors());
        Click(content, "Collapse inspector");
        inspector.IsVisible = false;
        content.UpdateLayout();
        Assert.Equal(.5d, canvas.Zoom, 4);
        Assert.Equal(60d, canvas.Child!.Bounds.Y, 3);
        inspector.IsVisible = true;
        content.Configure(new PreviewOptions("fixed", 1280, 720, "manual", 150, "light"));
        content.UpdateLayout();
        Assert.Equal(1.5d, canvas.Zoom);
        Assert.Equal(ThemeVariant.Light, sample.ActualThemeVariant);
        Assert.Equal(1280d, sample.Bounds.Width);
        Assert.True(canvas.Bounds.Width >= 1920d);
        Assert.True(canvas.Child!.ClipToBounds);
        content.Configure(new PreviewOptions("fixed", 0, 40, "manual", 0, "invalid"));
        content.UpdateLayout();
        Assert.Equal(1.5d, canvas.Zoom);
        content.Configure(new PreviewOptions(zoomPercent: 75));
        content.UpdateLayout();
        Assert.InRange(Math.Abs(sample.Bounds.Width * .75d - canvas.Bounds.Width), 0d, 1d);
        Assert.Equal(9, sample.Count.Value);
        Assert.Same(sample, canvas.GetVisualDescendants().OfType<PreviewSample>().Single());
        content.Configure(PreviewOptions.Default);
        content.UpdateLayout();
        Assert.Equal(1d, canvas.Zoom);
        Assert.Equal(canvas.Bounds.Size, sample.Bounds.Size);
        Assert.Equal(content.ActualThemeVariant, sample.ActualThemeVariant);
    });

    [Fact]
    public Task EditsRequiredParametersAndStateThroughTheLiveComponent() => Run(content =>
    {
        var sample = new PreviewSample();
        content.Show(sample);
        content.UpdateLayout();

        Assert.Equal(string.Empty, sample.Caption);
        Assert.True(sample.ShowCaption);
        Assert.Equal(4, content.GetVisualDescendants().OfType<PreviewValueEditor>().Count());
        var caption = Input<TextBox>(content, "Parameter Caption");
        caption.Text = "Score";
        Click(content, "Apply Parameter Caption");
        Assert.Equal("Score 3", Assert.IsType<TextBlock>(sample.Child).Text);

        Click(content, "State");
        var count = Input<TextBox>(content, "State Count");
        count.Text = "8";
        Click(content, "Apply State Count");
        Assert.Equal(8, sample.Count.Value);
        Assert.Equal("Score 8", Assert.IsType<TextBlock>(sample.Child).Text);
        sample.Count.Value = 5;
        Assert.Equal("5", count.Text);
        count.Text = "invalid";
        Click(content, "Apply State Count");
        Assert.Equal(5, sample.Count.Value);
        Click(content, "Reset State Count");
        Assert.Equal(3, sample.Count.Value);
        Assert.Equal("3", count.Text);

        Click(content, "Parameters");
        var toggle = Input<ToggleSwitch>(content, "Parameter ShowCaption");
        toggle.IsChecked = false;
        Assert.False(sample.ShowCaption);
        Click(content, "Reset Parameter ShowCaption");
        Assert.True(sample.ShowCaption);

        Click(content, "State");
        var alignment = Input<ComboBox>(content, "State Alignment");
        alignment.SelectedItem = HorizontalAlignment.Right;
        Assert.Equal(HorizontalAlignment.Right, sample.Alignment.Value);
        alignment.SelectedIndex = 0;
        Assert.Null(sample.Alignment.Value);
    });

    [Fact]
    public Task DraftFollowsExplicitConfirmationAndEscapeRestoresTheLatestValue() => Run(content =>
    {
        var sample = new PreviewSample();
        content.Show(sample);
        Click(content, "State");
        var count = Input<TextBox>(content, "State Count");
        var apply = Input<Button>(content, "Apply State Count");
        var reset = Input<Button>(content, "Reset State Count");
        Assert.False(apply.IsVisible);
        Assert.False(reset.IsEnabled);
        count.Text = "pending";
        Assert.True(apply.IsVisible);
        Assert.Equal(3, sample.Count.Value);
        KeyPress(count, Key.Enter);
        var error = Input<TextBlock>(content, "Error State Count");
        Assert.True(error.IsEffectivelyVisible);
        Assert.False(string.IsNullOrEmpty(error.Text));
        Assert.Contains("invalid", count.Classes);
        Assert.Equal(3, sample.Count.Value);

        sample.Count.Value = 17;
        Click(content, "Parameters");
        content.Width = 300d;
        content.Configure(new PreviewOptions(theme: "light", shellTheme: "dark", canvasDots: true));
        Click(content, "State");
        Assert.Equal("pending", count.Text);
        Assert.Equal(ThemeVariant.Light, sample.ActualThemeVariant);
        Assert.Equal(ThemeVariant.Dark, count.ActualThemeVariant);
        KeyPress(count, Key.Escape);
        Assert.Equal("17", count.Text);
        Assert.False(error.IsVisible);
        Assert.False(apply.IsVisible);

        count.Text = "42";
        KeyPress(count, Key.Enter);
        Assert.Equal(42, sample.Count.Value);
        Assert.False(apply.IsVisible);
        Click(content, "Reset State Count");
        Assert.Equal(3, sample.Count.Value);
        Assert.False(reset.IsEnabled);
    });

    [Fact]
    public Task ResetAffectsOnlyTheSelectedGroupAndSurfacesPartialFailures() => Run(content =>
    {
        var sample = new PreviewSample();
        content.Show(sample);
        var caption = Input<TextBox>(content, "Parameter Caption");
        caption.Text = "Points";
        KeyPress(caption, Key.Enter);
        sample.Count.Value = 14;
        sample.Alignment.Value = HorizontalAlignment.Center;
        Click(content, "State");
        var count = Input<TextBox>(content, "State Count");
        using var callback = sample.Count.Subscribe(_ => throw new InvalidOperationException("Callback failed"));
        Click(content, "Reset group");
        var error = Input<TextBlock>(content, "Error State Count");
        Assert.True(error.IsEffectivelyVisible);
        Assert.Equal("Callback failed", error.Text);
        Assert.Equal(sample.Count.Value.ToString(), count.Text);
        KeyPress(count, Key.Escape);
        Assert.False(error.IsVisible);
        Assert.Equal(sample.Count.Value.ToString(), count.Text);
        Assert.Null(sample.Alignment.Value);
        Assert.Equal("Points", sample.Caption);
        Click(content, "Parameters");
        Click(content, "Reset group");
        Assert.Equal(string.Empty, sample.Caption);
        Assert.False(Input<Button>(content, "Reset group").IsEnabled);
    });

    [Fact]
    public Task InspectorHidesEmptyGroupsAndScrollsWithinTheHeightBudget() => Run(content =>
    {
        content.Show(new InspectorSample(0));
        content.UpdateLayout();
        Assert.False(content.GetVisualDescendants().OfType<PreviewInspector>().Single().IsVisible);
        var sample = new InspectorSample(1);
        content.Width = 300d;
        content.Height = 210d;
        content.Show(sample);
        var state = Input<Button>(content, "State");
        Assert.True(state.IsEffectivelyVisible);
        Assert.False(Input<Button>(content, "Parameters").IsVisible);
        var inspector = content.GetVisualDescendants().OfType<PreviewInspector>().Single();
        Assert.Equal(36d, inspector.Bounds.Height);
        Click(content, "State");
        var flag = Input<CheckBox>(content, "State " + InspectorSample.LongName);
        Assert.True(flag.IsThreeState);
        Assert.Null(flag.IsChecked);
        Assert.True(flag.IsEffectivelyVisible);
        flag.IsChecked = true;
        Assert.True(sample.Flag.Value);
        flag.IsChecked = false;
        Assert.False(sample.Flag.Value);
        flag.IsChecked = null;
        Assert.Null(sample.Flag.Value);
        Assert.InRange(inspector.Bounds.Height, 37d, 84d);

        content.Show(new InspectorSample(20));
        content.UpdateLayout();
        inspector = content.GetVisualDescendants().OfType<PreviewInspector>().Single();
        Assert.Equal(20, inspector.GetVisualDescendants().OfType<PreviewValueEditor>().Count());
        Assert.True(inspector.Fields.IsVisible);
        Assert.True(inspector.Fields.Extent.Height > inspector.Fields.Viewport.Height);
        Assert.True(inspector.Fields.Extent.Width <= inspector.Fields.Viewport.Width);
        Assert.InRange(inspector.Bounds.Height, 37d, 84d);
        content.Height = 580d;
        content.Width = 520d;
        content.UpdateLayout();
        Assert.Equal(162d, inspector.Bounds.Height);
        Click(content, "Collapse inspector");
        content.Show(new PreviewSample());
        content.Configure(new PreviewOptions(shellTheme: "highContrast"));
        content.UpdateLayout();
        Assert.Equal(36d, content.GetVisualDescendants().OfType<PreviewInspector>().Single().Bounds.Height);
        Click(content, "Expand inspector");
        Assert.True(Input<TextBox>(content, "State Count").IsEffectivelyVisible);
    });

    [Fact]
    public Task ReleasesOnlyTheOldAssemblyPropertyRegistrations() => Run(content =>
    {
        var type = typeof(PreviewSample);
        var image = File.ReadAllBytes(type.Assembly.Location);
        using var revision = new PreviewAssembly(image);
        var previous = revision.CreateComponent(type.FullName!);
        content.Show(previous);
        var registry = AvaloniaPropertyRegistry.Instance;
        Assert.NotNull(registry.FindRegistered(previous.GetType(), nameof(PreviewSample.Caption)));

        content.Show(new PreviewSample());
        revision.Dispose();
        Assert.Null(registry.FindRegistered(previous.GetType(), nameof(PreviewSample.Caption)));
        Assert.NotNull(registry.FindRegistered(type, nameof(PreviewSample.Caption)));
        Assert.Throws<ObjectDisposedException>(() => revision.CreateComponent(type.FullName!));
    });

    [Fact]
    public Task KeepsLastSuccessfulViewAndUnsubscribesAfterReplacement() => Run(content =>
    {
        var previous = new PreviewSample();
        content.Show(previous);
        var oldEditor = Input<TextBox>(content, "State Count");
        Assert.Throws<InvalidOperationException>(() => content.Show(new PreviewSample { ThrowOnRender = true }));
        Assert.Same(previous, content.GetVisualDescendants().OfType<PreviewSample>().Single());
        previous.Count.Value = 6;
        Assert.Equal("6", oldEditor.Text);

        var replacement = new PreviewSample();
        content.Show(replacement);
        previous.Count.Value = 10;
        Assert.Equal("6", oldEditor.Text);
        Assert.Null(previous.Parent);
        Assert.Equal("3", Input<TextBox>(content, "State Count").Text);

        content.Show(new Border());
        Assert.Empty(content.GetVisualDescendants().OfType<PreviewInspector>());
        Assert.Null(replacement.Parent);
    });

    [Fact]
    public Task FixedViewportReportsMeasuredZoomAndKeepsItsFrameOutsideInput() => Run(content =>
    {
        var component = new Border();
        content.Width = 640d;
        content.Height = 480d;
        content.Show(component);
        var canvas = content.Canvas;
        var reports = new List<(long Revision, double Zoom)>();
        canvas.ZoomChanged += (revision, zoom) => reports.Add((revision, zoom));
        content.Configure(new PreviewOptions("fixed", 1280, 720, "fit", shellTheme: "dark", canvasDots: true));
        canvas.TrackDisplay(4);
        content.UpdateLayout();
        Assert.Equal((4L, .5d), reports[^1]);
        var frame = canvas.GetVisualChildren().OfType<Border>().Single();
        Assert.False(frame.IsHitTestVisible);
        Assert.Equal(new Rect(0d, 60d, 640d, 360d), frame.Bounds);
        Assert.Equal(new Size(1280d, 720d), component.Bounds.Size);
        var count = reports.Count;
        canvas.InvalidateArrange();
        content.UpdateLayout();
        Assert.Equal(count, reports.Count);
        content.Width = 320d;
        content.UpdateLayout();
        Assert.Equal((4L, .25d), reports[^1]);
        content.Configure(new PreviewOptions(shellTheme: "highContrast", canvasDots: true));
        canvas.TrackDisplay(5);
        content.UpdateLayout();
        Assert.Equal((5L, 1d), reports[^1]);
        Assert.False(frame.IsVisible);
        Assert.Null(component.Background);
    });

    private Task Run(Action<PreviewContent> verify)
    {
        return fixture.Session.Dispatch(() =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            using var content = new PreviewContent();
            var window = new Window { Width = 800, Height = 600, Content = content };
            try
            {
                window.Show();
                verify(content);
            }
            finally
            {
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static T Input<T>(PreviewContent content, string name) where T : Control
    {
        content.UpdateLayout();
        return content.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetName(x) == name);
    }

    private static void KeyPress(Control control, Key key)
    {
        var args = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key };
        control.RaiseEvent(args);
        Assert.True(args.Handled);
    }

    private static void Click(PreviewContent content, string label)
    {
        var button = Input<Button>(content, label);
        Assert.True(button.IsEffectivelyVisible, label);
        Assert.True(button.IsEffectivelyEnabled, label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
