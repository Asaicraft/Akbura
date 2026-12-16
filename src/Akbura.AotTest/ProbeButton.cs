using Avalonia.Controls;

namespace Akbura.AotTest;

/// <summary>
/// Combines an inherited click event with a CLR property for nested content.
/// </summary>
public sealed class ProbeButton : Button
{
    public TextBlock? Marker { get; set; }
}
