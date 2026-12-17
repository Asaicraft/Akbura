using Microsoft.CodeAnalysis.Text;

namespace Akbura.Playground.Browser.Workspace;

internal static class DocumentTextChanges
{
    /// <summary>
    /// Validates the complete Monaco change batch before constructing a replacement snapshot.
    /// Every edit in an event addresses the same old version, in descending source order.
    /// </summary>
    public static SourceText Apply(SourceText source, IReadOnlyList<DocumentTextChange> changes)
    {
        var edits = new TextChange[changes.Count];
        var previousStart = source.Length + 1L;
        var previousWasInsertion = false;
        var newLength = (long)source.Length;

        for (var index = 0; index < changes.Count; index++)
        {
            var change = changes[index];
            if (change.Text is null || change.RangeOffset < 0 || change.RangeLength < 0 ||
                change.RangeOffset > source.Length || change.RangeLength > source.Length - change.RangeOffset ||
                change.RangeOffset + (long)change.RangeLength > previousStart ||
                change.RangeOffset == previousStart && (change.RangeLength == 0 || previousWasInsertion))
            {
                throw new ArgumentException("Document changes must be valid, nonoverlapping UTF-16 ranges in descending order.", nameof(changes));
            }

            newLength += change.Text.Length - (long)change.RangeLength;
            previousStart = change.RangeOffset;
            previousWasInsertion = change.RangeLength == 0;
            edits[changes.Count - index - 1] = new TextChange(
                new TextSpan(change.RangeOffset, change.RangeLength), change.Text);
        }

        if (newLength > int.MaxValue)
        {
            throw new ArgumentException("The resulting document is too large.", nameof(changes));
        }

        return source.WithChanges(edits);
    }
}
