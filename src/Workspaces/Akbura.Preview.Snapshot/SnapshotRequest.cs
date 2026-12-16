using System.Collections.Immutable;

namespace Akbura.Preview.Snapshot;

/// <summary>
/// Describes one saved component revision to compile against a prepared project.
/// The worker writes a PNG on success, or a short UTF-8 diagnostic on failure.
/// </summary>
internal sealed record SnapshotRequest(
    string Project, ImmutableDictionary<string, string> GlobalProperties, string Document, string Source,
    int Width, int Height, string Theme)
{
    public const int MinSize = 64;
    public const int MaxSize = 2048;
    public const int MaxImageBytes = 8 * 1024 * 1024;
    public const int MissingOutput = 2;
    public const int CompileFailure = 3;
    public const int RenderFailure = 4;
    public const int ImageTooLarge = 5;
}
