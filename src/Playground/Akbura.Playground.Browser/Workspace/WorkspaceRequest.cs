namespace Akbura.Playground.Browser.Workspace;

/// <summary>
/// The worker protocol uses UTF-16 offsets, matching Monaco and Roslyn SourceText.
/// Document versions belong to the Monaco model; project versions include sibling edits.
/// </summary>
internal sealed class WorkspaceRequest
{
    public string Method { get; init; } = string.Empty;
    public string? Uri { get; init; }
    public string? ExampleId { get; init; }
    public int? Version { get; init; }
    public int? BaseVersion { get; init; }
    public int? ProjectVersion { get; init; }
    public int Position { get; init; }
    public string? Text { get; init; }
    public DocumentTextChange[]? Changes { get; init; }
    public string? CompletionId { get; init; }
    public int ItemId { get; init; }
    public string? TriggerCharacter { get; init; }
    public bool IsExplicit { get; init; }
    public bool IsIncomplete { get; init; }
}

internal sealed record DocumentTextChange(int RangeOffset, int RangeLength, string Text);

internal sealed record SourceRange(int Start, int Length);

internal sealed record SourceEdit(int Start, int Length, string Text);

internal sealed record CompletionSuggestion(
    int Id,
    string Label,
    string Kind,
    string? Detail,
    string FilterText,
    string SortText,
    SourceRange Range,
    string InsertText,
    SourceEdit[] AdditionalTextEdits,
    int CaretOffsetFromEnd,
    bool TriggerCompletionAfterInsert,
    string? Documentation = null);
