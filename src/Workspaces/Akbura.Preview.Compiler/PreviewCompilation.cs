using System.Collections.Immutable;

namespace Akbura.Preview.Compiler;

/// <summary>
/// Describes a preview image and its entry component, or the diagnostics that prevented emission.
/// </summary>
public sealed record PreviewCompilation(
    byte[]? AssemblyImage,
    string? ComponentTypeName,
    ImmutableArray<string> Diagnostics)
{
    public bool Success => AssemblyImage != null && ComponentTypeName != null;
}
