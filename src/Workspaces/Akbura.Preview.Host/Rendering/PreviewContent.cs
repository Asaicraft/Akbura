using Akbura.ComponentTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;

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
    private bool _initialExpansion = true;
    private readonly Expander _inputs = new()
    {
        Header = "Parameters and state",
        IsVisible = false,
        IsExpanded = true,
        HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
    private readonly ScrollViewer _scroll = new() { MaxHeight = 160 };

    public PreviewContent()
    {
        RowDefinitions = new RowDefinitions("*,Auto");
        _pan.Content = _canvas = new PreviewCanvas(_viewport);
        Children.Add(_pan);
        _inputs.Content = _scroll;
        SetRow(_inputs, 1);
        Children.Add(_inputs);
    }

    public void Configure(Client.PreviewOptions options) => _canvas.Configure(options, _pan);

    public void Show(Control component)
    {
        if (component is AkburaControl control)
        {
            InitializeRequiredParameters(control);
        }

        // Attach first so hooks have created their states. A failed render should leave
        // the previous component and its editors in place while the user fixes the file.
        var editors = new StackPanel { Margin = new Thickness(8), Spacing = 6 };
        try
        {
            _viewport.Children.Add(component);
            if (component is AkburaControl akbura)
            {
                AddEditors(editors, akbura);
            }
        }
        catch
        {
            ReleaseEditors(editors);
            _viewport.Children.Remove(component);
            throw;
        }

        ReleaseEditors(_scroll.Content as StackPanel);
        _scroll.Content = editors;
        _inputs.IsVisible = editors.Children.Count > 0;
        if (_initialExpansion && _inputs.IsVisible)
        {
            _inputs.IsExpanded = Bounds.Height >= 360d;
            _initialExpansion = false;
        }
        if (_viewport.Children.Count > 1)
        {
            _viewport.Children.RemoveAt(0);
        }
    }

    public void Dispose()
    {
        ReleaseEditors(_scroll.Content as StackPanel);
        _scroll.Content = null;
        _viewport.Children.Clear();
    }

    private static void InitializeRequiredParameters(AkburaControl component)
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

    private static void AddEditors(StackPanel editors, AkburaControl component)
    {
        foreach (var parameter in component.GetDiagnosticParameters())
        {
            var property = parameter.AvaloniaProperty;
            if (parameter.Binding != ParameterBinding.Out && !property.IsReadOnly &&
                PreviewValueEditor.Supports(property.PropertyType))
            {
                editors.Children.Add(new PreviewValueEditor(component, parameter));
            }
        }

        var states = component.GetDiagnosticStates();
        for (var index = 0; index < states.Length; index++)
        {
            var state = states[index];
            if (PreviewValueEditor.Supports(state.ValueType))
            {
                editors.Children.Add(new PreviewValueEditor(state, component.GetDiagnosticStateName(index)));
            }
        }
    }

    private static void ReleaseEditors(StackPanel? editors)
    {
        if (editors == null)
        {
            return;
        }

        foreach (PreviewValueEditor editor in editors.Children)
        {
            editor.Dispose();
        }
    }
}
