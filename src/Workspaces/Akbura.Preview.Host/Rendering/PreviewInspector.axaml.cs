using Akbura.ComponentTree;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SystemColors = System.Drawing.SystemColors;

namespace Akbura.Preview.Host;

/// <summary>
/// Owns the subscriptions for one rendered component. Both groups remain attached
/// while hidden so an uncommitted edit survives switching tabs and resizing.
/// </summary>
internal sealed partial class PreviewInspector : UserControl, IDisposable
{
    private const double HeaderHeight = 36d;
    internal const double StackedThreshold = 340d;
    private readonly List<PreviewValueEditor> _editors = new();
    private int _parameters;
    private bool _showStates;
    private bool? _expanded;
    private Size _available;

    public PreviewInspector()
    {
        InitializeComponent();
        ResetGroup.Content = PreviewValueEditor.ResetIcon();
    }

    internal void Bind(AkburaControl component, PreviewInspector? previous)
    {
        foreach (var parameter in component.GetDiagnosticParameters())
        {
            var property = parameter.AvaloniaProperty;
            if (parameter.Binding != ParameterBinding.Out && !property.IsReadOnly &&
                PreviewValueEditor.Supports(property.PropertyType))
            {
                Add(Parameters, new PreviewValueEditor(component, parameter));
            }
        }

        _parameters = _editors.Count;
        var states = component.GetDiagnosticStates();
        for (var index = 0; index < states.Length; index++)
        {
            var state = states[index];
            if (PreviewValueEditor.Supports(state.ValueType))
            {
                Add(States, new PreviewValueEditor(state, component.GetDiagnosticStateName(index)));
            }
        }

        IsVisible = _editors.Count > 0;
        if (!IsVisible)
            return;

        var stateCount = _editors.Count - _parameters;
        ParametersTab.IsVisible = _parameters > 0;
        StateTab.IsVisible = stateCount > 0;
        ParameterCount.Text = _parameters.ToString();
        StateCount.Text = stateCount.ToString();
        _showStates = _parameters == 0 || (stateCount > 0 && previous?._showStates == true);
        if (previous?.IsVisible == true && previous._showStates == _showStates)
            _expanded = previous._expanded;
        UpdateGroup();
    }

    private void Add(StackPanel panel, PreviewValueEditor editor)
    {
        _editors.Add(editor);
        editor.ResetAvailabilityChanged += UpdateReset;
        panel.Children.Add(editor);
    }

    internal void SetContrast(bool highContrast)
    {
        if (highContrast)
        {
            // These brushes are local to the inspector. Keep the application theme intact.
            Resources["InspectorSurface"] = Resources["InspectorField"] = Brush(SystemColors.Window);
            Resources["InspectorText"] = Resources["InspectorHint"] = Resources["InspectorLine"] =
                Resources["InspectorOutline"] = Resources["InspectorError"] = Brush(SystemColors.WindowText);
            Resources["InspectorAccent"] = Brush(SystemColors.HotTrack);
            Resources["InspectorBadge"] = Resources["InspectorActiveBadge"] = Brush(SystemColors.Window);
        }
        else if (Resources.Count > 0)
        {
            Resources.Clear();
        }

        static SolidColorBrush Brush(System.Drawing.Color color) => new(Color.FromRgb(color.R, color.G, color.B));
    }

    internal void SetSizeBudget(Size available)
    {
        var height = available.Height;
        if (!IsVisible || height <= 0d || !double.IsFinite(height))
            return;

        _available = available;
        var rows = Math.Min(3, Math.Max(_parameters, _editors.Count - _parameters));
        var rowHeight = available.Width < StackedThreshold ? 60d : 38d;
        var natural = HeaderHeight + rows * rowHeight + 12d;
        var limit = Math.Floor(height * .4d);
        if (_expanded == null)
        {
            _expanded = height - Math.Min(natural, limit) >= 180d;
            UpdateDisclosure();
        }
        Height = Math.Min(limit, _expanded == true ? natural : HeaderHeight);
    }

    private void SelectParameters(object? sender, RoutedEventArgs args) => Select(false);
    private void SelectState(object? sender, RoutedEventArgs args) => Select(true);

    private void Select(bool states)
    {
        _showStates = states;
        _expanded = true;
        UpdateGroup();
        SetSizeBudget(_available);
    }

    private void Toggle(object? sender, RoutedEventArgs args)
    {
        _expanded = _expanded != true;
        UpdateDisclosure();
        SetSizeBudget(_available);
    }

    private void UpdateDisclosure()
    {
        Fields.IsVisible = _expanded == true;
        Chevron.RenderTransform = Fields.IsVisible ? null : new RotateTransform(-90d);
        var action = Fields.IsVisible ? "Collapse inspector" : "Expand inspector";
        ToolTip.SetTip(Disclosure, action);
        AutomationProperties.SetName(Disclosure, action);
    }

    private void UpdateGroup()
    {
        Parameters.IsVisible = !_showStates;
        States.IsVisible = _showStates;
        ParametersTab.Classes.Set("selected", !_showStates);
        StateTab.Classes.Set("selected", _showStates);
        ToolTip.SetTip(ResetGroup, _showStates ? "Reset state" : "Reset parameters");
        Fields.Offset = default;
        UpdateDisclosure();
        UpdateReset();
    }

    private void UpdateReset()
    {
        foreach (var editor in CurrentEditors())
        {
            if (editor.CanReset)
            {
                ResetGroup.IsEnabled = true;
                return;
            }
        }
        ResetGroup.IsEnabled = false;
    }

    private void ResetSelected(object? sender, RoutedEventArgs args)
    {
        foreach (var editor in CurrentEditors())
        {
            if (editor.CanReset)
                editor.Reset();
        }
    }

    private ReadOnlySpan<PreviewValueEditor> CurrentEditors()
    {
        var editors = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_editors);
        return _showStates ? editors[_parameters..] : editors[.._parameters];
    }

    public void Dispose()
    {
        foreach (var editor in _editors)
        {
            editor.ResetAvailabilityChanged -= UpdateReset;
            editor.Dispose();
        }
        _editors.Clear();
    }
}
