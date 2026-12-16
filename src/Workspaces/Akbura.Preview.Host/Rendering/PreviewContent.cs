using Akbura.ComponentTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;

namespace Akbura.Preview.Host;

/// <summary>
/// Presents one live component with a collapsible editor for its simple parameters and state.
/// </summary>
internal sealed class PreviewContent : Grid, IDisposable
{
    private readonly Panel _viewport = new() { ClipToBounds = true };
    private readonly PreviewCanvas _canvas;
    private readonly ScrollViewer _pan = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        ClipToBounds = true
    };
    private readonly ThemeVariantScope _inspectorScope = new() { ClipToBounds = true };
    private PreviewInspector? _inspector;
    private string _shellTheme = "system";

    internal PreviewCanvas Canvas => _canvas;

    public PreviewContent()
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        _pan.Content = _canvas = new PreviewCanvas(_viewport);
        Children.Add(_pan);
        SetRow(_inspectorScope, 1);
        Children.Add(_inspectorScope);
    }

    public void Configure(Client.PreviewOptions options)
    {
        if (!options.IsValid())
            return;
        _canvas.Configure(options, _pan);
        if (_shellTheme == options.ShellTheme)
            return;
        _shellTheme = options.ShellTheme;
        _inspectorScope.RequestedThemeVariant = _shellTheme switch
        {
            "dark" => ThemeVariant.Dark,
            "light" => ThemeVariant.Light,
            "highContrast" => System.Drawing.SystemColors.Window.GetBrightness() < .5f
                ? ThemeVariant.Dark : ThemeVariant.Light,
            _ => ThemeVariant.Default
        };
        _inspector?.SetContrast(_shellTheme == "highContrast");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _inspector?.SetSizeBudget(availableSize);
        return base.MeasureOverride(availableSize);
    }

    public void Show(Control component)
    {
        if (component is AkburaControl control)
        {
            InitializeRequiredParameters(control);
        }

        // Attach first so hooks have created their states. A failed render should leave
        // the previous component and its editors in place while the user fixes the file.
        PreviewInspector? next = null;
        try
        {
            _viewport.Children.Add(component);
            if (component is AkburaControl akbura)
            {
                next = new PreviewInspector();
                next.Bind(akbura, _inspector);
                next.SetContrast(_shellTheme == "highContrast");
            }
            _inspectorScope.Child = next;
        }
        catch
        {
            next?.Dispose();
            _inspectorScope.Child = _inspector;
            _viewport.Children.Remove(component);
            throw;
        }

        _inspector?.Dispose();
        _inspector = next;
        if (_viewport.Children.Count > 1)
        {
            _viewport.Children.RemoveAt(0);
        }
    }

    public void Dispose()
    {
        _inspector?.Dispose();
        _inspector = null;
        _inspectorScope.Child = null;
        _viewport.Children.Clear();
    }

    internal static void InitializeRequiredParameters(AkburaControl component)
    {
        foreach (var parameter in component.GetDiagnosticParameters())
        {
            if (parameter.IsSet(component))
            {
                continue;
            }

            var property = parameter.AvaloniaProperty;
            var type = property.PropertyType;
            if (property.IsReadOnly || !PreviewValueEditor.Supports(type))
            {
                throw new InvalidOperationException(
                    $"Required parameter '{parameter.Name}' ({type.Name}) needs a default value for the preview.");
            }

            var value = type == typeof(string) ? string.Empty : Activator.CreateInstance(type);
            if (type.IsEnum && Enum.GetValues(type) is { Length: > 0 } values)
            {
                value = values.GetValue(0);
            }

            component.SetValue(property, value);
        }
    }
}
