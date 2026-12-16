using Akbura.Engine;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using System.Runtime.CompilerServices;

namespace Akbura.AotTest;

/// <summary>
/// Exercises the generated component and its styles inside the published executable.
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is ["--require-native"] && RuntimeFeature.IsDynamicCodeSupported)
            throw new InvalidOperationException("Run the published Native AOT executable.");

        AppBuilder.Configure<Application>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .UseAkbura()
            .SetupWithoutStarting();

        var component = new AotProbe();
        component.Resources["Accent"] = Colors.Teal;
        var window = new Window { Width = 320, Height = 240, Content = component };
        window.Show();
        try
        {
            var button = VerifyView(component, "Count", 0, 120);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            VerifyView(component, "Count", 1, 120);

            component.Label = "Total";
            component.Resources["Accent"] = Brushes.Blue;
            button.IsEnabled = false;
            VerifyView(component, "Total", 1, 160);
            button.IsEnabled = true;
            VerifyView(component, "Total", 1, 120);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        Console.WriteLine($"Akbura smoke test passed. Dynamic code supported: {RuntimeFeature.IsDynamicCodeSupported}.");
    }

    private static ProbeButton VerifyView(AotProbe component, string label, int count, double width)
    {
        Dispatcher.UIThread.RunJobs();
        if (component.Child is not StackPanel panel ||
            panel.Children is not [ProbeButton button, TextBlock summary, ProbeItems items, TextBlock first, TextBlock second])
            throw new InvalidOperationException("Unexpected component tree.");

        if (button.Marker?.Text != "Marker")
            throw new InvalidOperationException("The nested CLR property was not assigned.");
        if (items.Content is not [Border item] || ((ILogical)item).LogicalParent != items)
            throw new InvalidOperationException("The content collection lost its logical parent.");
        if (!Equals(button.Content, label) || button.Width != width)
            throw new InvalidOperationException($"Unexpected button content '{button.Content}' or width {button.Width}.");
        if (summary.Text != $"{label}: {count}")
            throw new InvalidOperationException($"Unexpected bound text '{summary.Text}'.");
        if (summary.Foreground is not ISolidColorBrush brush ||
            brush.Color != (label == "Count" ? Colors.Teal : Colors.Blue))
            throw new InvalidOperationException("The dynamic resource did not produce the expected brush.");
        if (first.Text != count.ToString() || second.Text != (count + 1).ToString())
            throw new InvalidOperationException($"Unexpected list values '{first.Text}', '{second.Text}'.");
        return button;
    }
}
