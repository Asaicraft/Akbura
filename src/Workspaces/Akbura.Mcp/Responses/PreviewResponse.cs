namespace Akbura.Mcp;

/// <summary>
/// Identifies the saved revision and logical viewport of a rendered PNG.
/// Image bytes travel exclusively in the MCP image content block.
/// </summary>
internal sealed record PreviewResponse(
    string Status,
    string? DocumentPath,
    int Width,
    int Height,
    string Theme,
    SnapshotResponse? Snapshot,
    ToolDiagnostic? Error);
