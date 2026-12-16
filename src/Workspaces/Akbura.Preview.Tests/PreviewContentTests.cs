using Akbura.Preview.Host;
using Akbura.Preview.Client;
using Avalonia.Styling;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;

namespace Akbura.Preview.Tests;

/// <summary>
/// Verifies the live editor against Avalonia's headless dispatcher and the real Akbura runtime.
/// </summary>
public sealed class PreviewContentTests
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
        var expander = content.GetVisualDescendants().OfType<Expander>().Single();
        sample.Count.Value = 9;
        var count = Input<TextBox>(content, "State Count");
        Assert.Equal("9", count.Text);
        content.Configure(new PreviewOptions("fixed", 1280, 720, "fit", theme: "dark"));
        content.UpdateLayout();
        Assert.Equal(ThemeVariant.Dark, sample.ActualThemeVariant);
        Assert.Equal(new Size(1280, 720), sample.Bounds.Size);
        Assert.True(canvas.Zoom < .5d);
        Assert.DoesNotContain(canvas, count.GetVisualAncestors());
        expander.IsExpanded = false;
        expander.IsVisible = false;
        content.UpdateLayout();
        Assert.Equal(.5d, canvas.Zoom, 4);
        Assert.Equal(60d, canvas.Child!.Bounds.Y, 3);
        expander.IsVisible = true;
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
        Click(caption, "Apply");
        Assert.Equal("Score 3", Assert.IsType<TextBlock>(sample.Child).Text);

        var count = Input<TextBox>(content, "State Count");
        count.Text = "8";
        Click(count, "Apply");
        Assert.Equal(8, sample.Count.Value);
        Assert.Equal("Score 8", Assert.IsType<TextBlock>(sample.Child).Text);
        sample.Count.Value = 5;
        Assert.Equal("5", count.Text);
        count.Text = "invalid";
        Click(count, "Apply");
        Assert.Equal(5, sample.Count.Value);
        Click(count, "Reset");
        Assert.Equal(3, sample.Count.Value);
        Assert.Equal("3", count.Text);

        var toggle = Input<CheckBox>(content, "Parameter ShowCaption");
        toggle.IsChecked = false;
        Assert.False(sample.ShowCaption);
        Click(toggle, "Reset");
        Assert.True(sample.ShowCaption);

        var alignment = Input<ComboBox>(content, "State Alignment");
        alignment.SelectedItem = HorizontalAlignment.Right;
        Assert.Equal(HorizontalAlignment.Right, sample.Alignment.Value);
        alignment.SelectedIndex = 0;
        Assert.Null(sample.Alignment.Value);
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
        Assert.False(content.GetVisualDescendants().OfType<Expander>().Single().IsVisible);
        Assert.Null(replacement.Parent);
    });

    private static async Task Run(Action<PreviewContent> verify)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(PreviewContentTests));
        await session.Dispatch(() =>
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

    private static void Click(Control input, string label)
    {
        var editor = Assert.IsType<PreviewValueEditor>(input.Parent);
        var button = editor.Children.OfType<Button>().Single(x => Equals(x.Content, label));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
