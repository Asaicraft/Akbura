using Microsoft.CodeAnalysis.Text;

namespace Akbura.Workspaces.UnitTests;

public sealed partial class WorkspaceCompletionTests
{
    [Fact]
    public void ProjectedCompletionCanPublishCanonicalEditsWithoutResolvingDocumentation()
    {
        const string sourceWithCaret = """
            namespace Gallery;
            using Avalonia.Controls;
            state int count = 0;
            <StackPanel Width={cou|}/>
            """;
        var position = sourceWithCaret.IndexOf('|');
        var source = sourceWithCaret.Remove(position, 1);
        WithWorkspace(source, (workspace, context, document) =>
        {
            var service = workspace.LanguageServices.ProjectedCSharp;
            var eager = service.GetCompletionsAsync(document, context, position,
                new(true, false, '\0') { IncludeCanonicalChanges = true }).GetAwaiter().GetResult();
            Assert.NotNull(eager);
            var item = Assert.Single(eager.Value.Items, item => item.DisplayText == "count");
            Assert.NotNull(item.Change);
            var resolution = service.ResolveCompletionAsync(document, context, position, item.ResolveKey)
                .GetAwaiter().GetResult();
            Assert.NotNull(resolution);
            Assert.Equal(resolution.Change.NewPosition, item.Change.NewPosition);
            Assert.Equal(
                resolution.Change.Changes.Select(edit => (edit.Span.Start, edit.Span.Length, edit.NewText)).ToArray(),
                item.Change.Changes.Select(edit => (edit.Span.Start, edit.Span.Length, edit.NewText)).ToArray());
            Assert.Contains("Width={count}", SourceText.From(source).WithChanges(item.Change.Changes).ToString());

            var lazy = service.GetCompletionsAsync(document, context, position, new(true, false, '\0'))
                .GetAwaiter().GetResult();
            Assert.NotNull(lazy);
            Assert.All(lazy.Value.Items, candidate => Assert.Null(candidate.Change));
        });
    }
}
