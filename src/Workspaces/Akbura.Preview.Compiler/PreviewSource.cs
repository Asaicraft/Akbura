using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using System.Text;

namespace Akbura.Preview.Compiler;

/// <summary>
/// Keeps the editor snapshot and its narrow change range for the incremental parser.
/// </summary>
internal sealed class PreviewSource(string path, SourceText text, string? buffer = null) : AdditionalText
{
    public override string Path => path;

    public override SourceText GetText(CancellationToken cancellationToken = default) => text;

    public static PreviewSource Create(string path, string content) =>
        new(path, SourceText.From(content, Encoding.UTF8), content);

    public PreviewSource WithContent(string updated)
    {
        var content = buffer ?? text.ToString();
        var start = content.AsSpan().CommonPrefixLength(updated);
        if (start == content.Length && start == updated.Length)
        {
            return this;
        }

        var oldEnd = content.Length;
        var newEnd = updated.Length;
        while (oldEnd > start && newEnd > start && content[oldEnd - 1] == updated[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        var change = new TextChange(TextSpan.FromBounds(start, oldEnd), updated[start..newEnd]);
        return new PreviewSource(Path, text.WithChanges(change), updated);
    }
}
