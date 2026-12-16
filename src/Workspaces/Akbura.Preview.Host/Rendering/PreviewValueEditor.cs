using Akbura.ComponentTree;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Globalization;

namespace Akbura.Preview.Host;

/// <summary>
/// Edits one descriptor through the same notifications used by generated components.
/// </summary>
internal sealed class PreviewValueEditor : Grid, IDisposable
{
    private const string NullOption = "(null)";
    private readonly Type _type;
    private readonly object? _initial;
    private AkburaControl? _component;
    private AvaloniaProperty? _property;
    private State? _state;
    private readonly Control _input;
    private readonly StackPanel _label = new() { Orientation = Orientation.Horizontal, Spacing = 8d };
    private readonly TextBlock _name = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _shortType = new() { Classes = { "detail" } };
    private readonly TextBlock _error = new()
    {
        Classes = { "error" }, IsVisible = false, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
    };
    private readonly Button _reset = new() { Classes = { "inspector" }, Content = ResetIcon() };
    private readonly Button? _apply;
    private bool _refreshing;
    private bool _disposed;
    private double _lastWidth = -1d;
    private string _modelText = "";

    internal event Action? ResetAvailabilityChanged;
    internal bool CanReset => _reset.IsEnabled;

    public PreviewValueEditor(AkburaControl component, Parameter parameter)
        : this("Parameter", parameter.Name, parameter.AvaloniaProperty.PropertyType,
            component.GetValue(parameter.AvaloniaProperty))
    {
        _component = component;
        _property = parameter.AvaloniaProperty;
        Refresh(_initial);
        component.PropertyChanged += OnParameterChanged;
    }

    public PreviewValueEditor(State state, string name)
        : this("State", name, state.ValueType, state.BoxedInitialValue)
    {
        _state = state;
        Refresh(state.BoxedValue);
        state.ValueChanged += OnStateChanged;
    }

    private PreviewValueEditor(string kind, string name, Type type, object? initial)
    {
        _type = type;
        _initial = initial;
        ColumnDefinitions = new ColumnDefinitions("2*,3*,26");
        RowDefinitions = new RowDefinitions("Auto,28,Auto");
        ColumnSpacing = 8d;
        Margin = new Thickness(0, 5);

        _name.Text = name;
        _label.VerticalAlignment = VerticalAlignment.Center;
        _shortType.VerticalAlignment = VerticalAlignment.Center;
        _shortType.Text = TypeName(type);
        _label.Children.Add(_name);
        _label.Children.Add(_shortType);
        var description = $"{kind} {name}";
        var typeLabel = Nullable.GetUnderlyingType(type) is { } underlying ? underlying.FullName + "?" : type.FullName;
        ToolTip.SetTip(_label, $"{description} ({typeLabel})");
        Children.Add(_label);

        _input = CreateInput();
        if (_input is TextBox text)
        {
            _apply = new Button
            {
                Classes = { "inspector", "apply" }, IsVisible = false,
                Content = new PathIcon { Width = 14, Height = 12, Data = Geometry.Parse("M0,6 L2,4 L6,8 L14,0 L16,2 L6,12 Z") }
            };
            AutomationProperties.SetName(_apply, "Apply " + description);
            ToolTip.SetTip(_apply, "Apply (Enter)");
            _apply.Click += (_, _) => ApplyText(text.Text);
            text.InnerRightContent = _apply;
            text.PropertyChanged += OnTextChanged;
            text.KeyDown += OnKeyDown;
        }
        AutomationProperties.SetName(_input, description);
        SetRow(_input, 1);
        Children.Add(_input);

        _reset.Click += (_, _) => Reset();
        AutomationProperties.SetName(_reset, "Reset " + description);
        ToolTip.SetTip(_reset, "Reset " + name);
        SetColumn(_reset, 2);
        SetRow(_reset, 1);
        Children.Add(_reset);
        AutomationProperties.SetName(_error, "Error " + description);
        SetRow(_error, 2);
        Children.Add(_error);
    }

    internal static PathIcon ResetIcon() => new()
    {
        Width = 14, Height = 14,
        Data = Geometry.Parse("M2,1 H3.5 V3.4 A7,7 0 1 1 1.4,10 H3 A5.5,5.5 0 1 0 4.1,5 H8 V6.5 H2 Z")
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_lastWidth != availableSize.Width)
        {
            // Allow for the 12 DIP side margins, 26 DIP Reset and two 8 DIP gaps.
            _lastWidth = availableSize.Width;
            var narrow = _lastWidth < PreviewInspector.StackedThreshold - 24d;
            var width = narrow ? _lastWidth : Math.Floor((_lastWidth - 42d) * .4d);
            SetRow(_label, narrow ? 0 : 1);
            SetColumnSpan(_label, narrow ? 3 : 1);
            _label.Margin = narrow ? new Thickness(0, 0, 0, 4) : default;
            SetColumn(_input, narrow ? 0 : 1);
            SetColumnSpan(_input, narrow ? 2 : 1);
            SetColumn(_error, narrow ? 0 : 1);
            SetColumnSpan(_error, narrow ? 3 : 2);
            _name.MaxWidth = width;
            _name.Measure(Size.Infinity);
            _shortType.IsVisible = true;
            _shortType.Measure(Size.Infinity);
            _shortType.IsVisible = _name.DesiredSize.Width + _label.Spacing + _shortType.DesiredSize.Width <= width;
        }
        return base.MeasureOverride(availableSize);
    }

    private static string TypeName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return TypeName(underlying) + "?";
        if (type.IsEnum)
            return type.Name;
        return Type.GetTypeCode(type) switch
        {
            TypeCode.Boolean => "bool", TypeCode.Int16 => "short", TypeCode.UInt16 => "ushort",
            TypeCode.Int32 => "int", TypeCode.UInt32 => "uint", TypeCode.Int64 => "long",
            TypeCode.UInt64 => "ulong", TypeCode.Single => "float", _ => type.Name.ToLowerInvariant()
        };
    }

    public static bool Supports(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || Type.GetTypeCode(underlying) is
            TypeCode.String or TypeCode.Char or TypeCode.Boolean or
            TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16 or
            TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 or
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal;
    }

    public void Dispose()
    {
        _disposed = true;
        if (_state != null)
        {
            _state.ValueChanged -= OnStateChanged;
            _state = null;
        }
        if (_component != null)
        {
            _component.PropertyChanged -= OnParameterChanged;
            _component = null;
            _property = null;
        }
        if (_input is ComboBox combo)
            combo.IsDropDownOpen = false;
    }

    private Control CreateInput()
    {
        var nullable = Nullable.GetUnderlyingType(_type);
        var type = nullable ?? _type;
        if (type == typeof(bool))
        {
            if (nullable == null)
            {
                var toggle = new ToggleSwitch { OffContent = "false", OnContent = "true", MinHeight = 0, Height = 28 };
                toggle.IsCheckedChanged += (_, _) => Commit(toggle.IsChecked);
                return toggle;
            }
            var check = new CheckBox { IsThreeState = true, MinHeight = 0, Height = 28 };
            check.IsCheckedChanged += (_, _) => Commit(check.IsChecked);
            return check;
        }
        if (type.IsEnum)
        {
            var combo = new ComboBox { Classes = { "field" } };
            if (nullable != null)
            {
                combo.Items.Add(NullOption);
            }
            foreach (var value in Enum.GetValues(type))
            {
                combo.Items.Add(value);
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is { } selected)
                {
                    Commit(selected is NullOption ? null : selected);
                }
            };
            return combo;
        }

        return new TextBox { Classes = { "field" }, PlaceholderText = nullable != null ? NullOption : TypeName(type) };
    }

    private object? CurrentValue => _state != null ? _state.BoxedValue : _component!.GetValue(_property!);

    private void OnTextChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (_refreshing || _disposed || args.Property != TextBox.TextProperty)
            return;

        _apply!.IsVisible = (((TextBox)_input).Text ?? "") != _modelText;
        ClearError();
        UpdateReset(CurrentValue);
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (_disposed || !(_apply!.IsVisible || _error.IsVisible))
            return;
        if (args.Key == Key.Enter)
            ApplyText(((TextBox)_input).Text);
        else if (args.Key == Key.Escape)
            Refresh(CurrentValue, discard: true);
        else
            return;
        args.Handled = true;
    }

    private void ApplyText(string? text)
    {
        if (_disposed)
            return;
        var nullable = Nullable.GetUnderlyingType(_type);
        try
        {
            var value = nullable != null && string.IsNullOrEmpty(text)
                ? null
                : Convert.ChangeType(text ?? string.Empty, nullable ?? _type, CultureInfo.InvariantCulture);
            Commit(value);
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            ShowError(exception.Message);
        }
    }

    internal void Reset() => Commit(_initial);

    private void Commit(object? value)
    {
        if (_refreshing || _disposed)
        {
            return;
        }

        try
        {
            if (_state != null)
            {
                _state.BoxedValue = value;
            }
            else
            {
                _component!.SetCurrentValue(_property!, value);
            }
        }
        catch (Exception exception)
        {
            // A synchronous callback can throw after changing the model.
            Refresh(CurrentValue, discard: true);
            ShowError(exception.Message);
            return;
        }
        Refresh(CurrentValue, discard: true);
    }

    private void OnStateChanged(State state) => Refresh(state.BoxedValue);

    private void OnParameterChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == _property)
        {
            Refresh(args.NewValue);
        }
    }

    private void Refresh(object? value, bool discard = false)
    {
        _refreshing = true;
        try
        {
            switch (_input)
            {
                case ToggleSwitch toggle:
                    toggle.IsChecked = (bool?)value;
                    break;
                case CheckBox check:
                    check.IsChecked = (bool?)value;
                    check.Content = value switch { true => "true", false => "false", _ => "null" };
                    break;
                case ComboBox combo:
                    combo.SelectedItem = value ?? NullOption;
                    break;
                case TextBox text:
                    _modelText = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                    if (!discard && _apply!.IsVisible && text.Text != _modelText)
                        return;
                    _apply!.IsVisible = false;
                    text.Text = _modelText;
                    break;
            }
            ClearError();
        }
        finally
        {
            _refreshing = false;
            UpdateReset(value);
        }
    }

    private void ClearError()
    {
        if (!_error.IsVisible)
            return;
        _error.IsVisible = false;
        _input.Classes.Remove("invalid");
        ToolTip.SetTip(_input, null);
    }

    private void ShowError(string message)
    {
        _input.Classes.Add("invalid");
        _error.Text = message;
        _error.IsVisible = true;
        ToolTip.SetTip(_input, message);
        UpdateReset(CurrentValue);
    }

    private void UpdateReset(object? value)
    {
        var enabled = _error.IsVisible || _apply?.IsVisible == true || !Equals(value, _initial);
        if (_reset.IsEnabled == enabled)
            return;
        _reset.IsEnabled = enabled;
        ResetAvailabilityChanged?.Invoke();
    }
}
