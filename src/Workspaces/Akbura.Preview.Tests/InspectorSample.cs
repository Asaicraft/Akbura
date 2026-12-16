using Akbura.ComponentTree;
using Akbura.Engine;
using Avalonia;
using Avalonia.Controls;
using System.Collections.Immutable;

namespace Akbura.Preview.Tests;

/// <summary>
/// A component with a variable number of state editors and no parameters.
/// </summary>
internal sealed class InspectorSample : AkburaControl
{
    internal const string LongName = "ThisIsAnExceptionallyLongNullableStateName";
    private readonly ImmutableArray<State> _states;
    private readonly Border _body = new();

    internal InspectorSample(int count) : base(AkburaEngine.Empty)
    {
        var states = ImmutableArray.CreateBuilder<State>(count);
        for (var i = 0; i < count; i++)
        {
            if (i == 0)
                states.Add(CreateState(new StateInfo<bool?>(LongName, static _ => null)));
            else
                states.Add(CreateState(new StateInfo<int>("Value" + i, static _ => 0)));
        }
        _states = states.MoveToImmutable();
    }

    internal State<bool?> Flag => (State<bool?>)_states[0];

    protected override Control FirstUpdate() => _body;
    protected override Control Update() => _body;
    protected override ImmutableArray<Parameter> GetParameters() => [];
    protected override ImmutableArray<AvaloniaProperty<IAkburaCommand>> GetCommands() => [];
    protected override ImmutableArray<InjectService> GetServices() => [];
    protected override ImmutableArray<State> GetStates() => _states;
}
