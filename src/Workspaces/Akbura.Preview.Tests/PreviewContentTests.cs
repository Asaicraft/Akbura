using Akbura.Preview.Host;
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
