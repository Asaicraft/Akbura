using Microsoft.CodeAnalysis.Text;
using System.Collections.Immutable;

namespace Akbura.Workspaces.Completion;

/// <summary>
/// Contains completion items and the source span replaced on commit.
/// </summary>
public readonly struct AkburaCompletionResult
{
    private readonly ImmutableArray<AkburaCompletionItem> _items;

    public AkburaCompletionResult(
        TextSpan applicableSpan,
        ImmutableArray<AkburaCompletionItem> items)
        : this(applicableSpan, items, isIncomplete: false)
    {
    }

    public AkburaCompletionResult(
        TextSpan applicableSpan,
        ImmutableArray<AkburaCompletionItem> items,
        bool isIncomplete)
    {
        ApplicableSpan = applicableSpan;
        _items = items.IsDefault
            ? ImmutableArray<AkburaCompletionItem>.Empty
            : items;
        IsIncomplete = isIncomplete;
    }

    public TextSpan ApplicableSpan { get; }

    public ImmutableArray<AkburaCompletionItem> Items => _items.IsDefault
        ? ImmutableArray<AkburaCompletionItem>.Empty
        : _items;

    /// <summary>
    /// Gets whether another completion request should be made after the user
    /// types more text or a newer semantic snapshot becomes available.
    /// </summary>
    public bool IsIncomplete { get; }

    public bool IsEmpty => _items.IsDefaultOrEmpty;

    /// <summary>
    /// Builds an item's edits from this list and its original document and caret position.
    /// After an edit, use <see cref="IAkburaCompletionService.GetCompletionChange"/> to recalculate the span.
    /// </summary>
    public AkburaCompletionChange GetCompletionChange(
        AkburaSyntacticDocument document,
        int position,
        int itemIndex,
        CancellationToken cancellationToken = default)
    {
        if (document == null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if ((uint)itemIndex >= (uint)Items.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(itemIndex));
        }

        if (!ApplicableSpan.IntersectsWith(position) || ApplicableSpan.End > document.Text.Length)
        {
            throw new ArgumentException("The completion span must include the caret and fit in the document.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        return AkburaCompletionService.CreateCompletionChange(document, position, Items[itemIndex], ApplicableSpan);
    }
}
