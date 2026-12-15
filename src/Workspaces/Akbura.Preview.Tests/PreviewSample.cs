using Akbura.ComponentTree;
using Akbura.Engine;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Collections.Immutable;

namespace Akbura.Preview.Tests;

/// <summary>
/// Exposes the descriptor contract emitted by the generator for a component with editable inputs.
/// </summary>
internal sealed class PreviewSample : AkburaControl
{
    private static readonly Parameter<PreviewSample, string> s_caption =
        Parameter.Create<PreviewSample, string>(nameof(Caption));
    private static readonly Parameter<PreviewSample, bool> s_visible =
        Parameter.Create<PreviewSample, bool>(nameof(ShowCaption), defaultValue: true);
    private static readonly ImmutableArray<Parameter> s_parameters =
    [
        s_caption,
        s_visible,
        Parameter.Create<PreviewSample, int>("Output", parameterBinding: ParameterBinding.Out),
        Parameter.CreateReadOnly<PreviewSample, string>("Summary", static owner => owner.Caption),
    ];

    private readonly TextBlock _text = new();
    private readonly ImmutableArray<State> _states;

    public PreviewSample() : base(AkburaEngine.Empty)
    {
        Count = CreateState(new StateInfo<int>("Count", static _ => 3));
        Alignment = CreateState(new StateInfo<HorizontalAlignment?>("Alignment", static _ => null));
        _states = [Count, Alignment, CreateState(new StateInfo<object>("Model", static _ => new object()))];
    }

    public string Caption => GetValue(s_caption.AvaloniaProperty);
    public bool ShowCaption => GetValue(s_visible.AvaloniaProperty);
    public State<int> Count { get; }
    public State<HorizontalAlignment?> Alignment { get; }
    public bool ThrowOnRender { get; init; }

    protected override Control FirstUpdate() => _text;

    protected override Control Update()
    {
        if (ThrowOnRender)
        {
            throw new InvalidOperationException("Cannot render the sample.");
        }

        _text.Text = $"{(ShowCaption ? Caption : string.Empty)} {Count.Value}";
        return _text;
    }

    protected override ImmutableArray<Parameter> GetParameters() => s_parameters;
    protected override ImmutableArray<AvaloniaProperty<IAkburaCommand>> GetCommands() => [];
    protected override ImmutableArray<InjectService> GetServices() => [];
    protected override ImmutableArray<State> GetStates() => _states;
}
