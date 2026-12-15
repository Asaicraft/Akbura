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
    private readonly AkburaControl? _component;
    private readonly AvaloniaProperty? _property;
    private readonly State? _state;
    private readonly Control _input;
    private readonly TextBlock _error = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private bool _refreshing;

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
        ColumnDefinitions = new ColumnDefinitions("2*,3*,Auto,Auto");
        RowDefinitions = new RowDefinitions("Auto,Auto");
        ColumnSpacing = 6;

        var label = new TextBlock
        {
            Text = name,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(label, $"{kind} {name} ({type.Name})");
        Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { label, new TextBlock { Text = kind, FontSize = 11, Opacity = 0.7 } },
        });

        _input = CreateInput();
        AutomationProperties.SetName(_input, $"{kind} {name}");
        SetColumn(_input, 1);
        Children.Add(_input);

        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) => Commit(_initial);
        SetColumn(reset, 3);
        Children.Add(reset);
        SetRow(_error, 1);
        SetColumnSpan(_error, 4);
        Children.Add(_error);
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
        if (_state != null)
        {
            _state.ValueChanged -= OnStateChanged;
        }
        if (_component != null)
        {
            _component.PropertyChanged -= OnParameterChanged;
        }
    }

    private Control CreateInput()
    {
        var nullable = Nullable.GetUnderlyingType(_type);
        var type = nullable ?? _type;
        if (type == typeof(bool))
        {
            var check = new CheckBox { IsThreeState = nullable != null };
            check.IsCheckedChanged += (_, _) => Commit(check.IsChecked);
            return check;
        }
        if (type.IsEnum)
        {
            var combo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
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

        var text = new TextBox { PlaceholderText = nullable != null ? NullOption : type.Name };
        var apply = new Button { Content = "Apply" };
        apply.Click += (_, _) => ApplyText(text.Text);
        text.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                ApplyText(text.Text);
            }
        };
        SetColumn(apply, 2);
        Children.Add(apply);
        return text;
    }

    private void ApplyText(string? text)
    {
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

    private void Commit(object? value)
    {
        if (_refreshing)
        {
            return;
        }

        try
        {
            if (_state != null)
            {
                _state.BoxedValue = value;
                Refresh(_state.BoxedValue);
            }
            else
            {
                _component!.SetCurrentValue(_property!, value);
                Refresh(_component.GetValue(_property!));
            }
        }
        catch (Exception exception)
        {
            // Component callbacks run synchronously and can reject an edit.
            ShowError(exception.Message);
        }
    }

    private void OnStateChanged(State state) => Refresh(state.BoxedValue);

    private void OnParameterChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == _property)
        {
            Refresh(args.NewValue);
        }
    }

    private void Refresh(object? value)
    {
        _refreshing = true;
        try
        {
            _error.IsVisible = false;
            switch (_input)
            {
                case CheckBox check:
                    check.IsChecked = (bool?)value;
                    break;
                case ComboBox combo:
                    combo.SelectedItem = value ?? NullOption;
                    break;
                case TextBox text:
                    text.Text = Convert.ToString(value, CultureInfo.InvariantCulture);
                    break;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ShowError(string message)
    {
        _error.Text = message;
        _error.IsVisible = true;
    }
}
