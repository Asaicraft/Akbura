using Akbura.Workspaces.Completion;
using Microsoft.CodeAnalysis.Text;

namespace Akbura.Playground.Browser.Workspace;

internal static class CompletionChanges
{
    public static CompletionSuggestion Adapt(
        CompletionSuggestion suggestion, AkburaCompletionChange change, int sourceLength, int position)
    {
        var edits = change.Changes.OrderBy(edit => edit.Span.Start).ThenBy(edit => edit.Span.Length).ToList();
        var previousEnd = -1;
        var previousStart = -1;
        var resultingLength = (long)sourceLength;
        foreach (var edit in edits)
        {
            if (edit.Span.Start > sourceLength || edit.Span.Length > sourceLength - edit.Span.Start ||
                edit.Span.Start < previousEnd || edit.Span.Start == previousStart && edit.Span.Length == 0)
            {
                throw new InvalidOperationException("Completion returned invalid or overlapping source edits.");
            }
            previousEnd = edit.Span.End;
            previousStart = edit.Span.Start;
            resultingLength += (edit.NewText?.Length ?? 0) - (long)edit.Span.Length;
        }
        if (edits.Count == 0 || change.NewPosition < 0 || change.NewPosition > resultingLength)
        {
            throw new InvalidOperationException("Completion returned an invalid caret position.");
        }

        var primaryIndex = edits.FindLastIndex(edit =>
            edit.Span.Start <= position && position <= edit.Span.End);
        if (primaryIndex < 0)
        {
            throw new InvalidOperationException("Completion did not provide a replacement at the requested position.");
        }

        var primary = edits[primaryIndex];
        edits.RemoveAt(primaryIndex);
        // Monaco rejects an additional insertion at the primary replacement's start.
        // Workspaces deliberately permits this case for a leading namespace import.
        var leadingIndex = edits.FindIndex(edit => edit.Span.Start == primary.Span.Start && edit.Span.Length == 0);
        if (leadingIndex >= 0)
        {
            primary = new TextChange(primary.Span, (edits[leadingIndex].NewText ?? string.Empty) + primary.NewText);
            edits.RemoveAt(leadingIndex);
        }

        var inserted = primary.NewText ?? string.Empty;
        var shiftBeforePrimary = edits.Where(edit => edit.Span.End <= primary.Span.Start)
            .Sum(edit => (edit.NewText?.Length ?? 0) - edit.Span.Length);
        var caretOffsetFromEnd = primary.Span.Start + shiftBeforePrimary + inserted.Length - change.NewPosition;
        if (caretOffsetFromEnd < 0 || caretOffsetFromEnd > inserted.Length)
        {
            throw new InvalidOperationException($"Completion '{suggestion.Label}' caret {change.NewPosition} must lie inside " +
                $"its primary insertion [{primary.Span.Start + shiftBeforePrimary}, " +
                $"{primary.Span.Start + shiftBeforePrimary + inserted.Length}].");
        }

        return suggestion with
        {
            Range = new SourceRange(primary.Span.Start, primary.Span.Length),
            InsertText = inserted,
            AdditionalTextEdits = edits.Select(edit =>
                new SourceEdit(edit.Span.Start, edit.Span.Length, edit.NewText ?? string.Empty)).ToArray(),
            CaretOffsetFromEnd = caretOffsetFromEnd,
            TriggerCompletionAfterInsert = change.TriggerNextCompletion,
        };
    }
}
