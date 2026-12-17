using Microsoft.CodeAnalysis.Text;

namespace Akbura.Workspaces.UnitTests;

public sealed partial class WorkspaceCompletionTests
{
    [Fact]
    public void ProjectedCompletionPublishesCanonicalNamespaceImportForUnimportedBclType()
    {
        const string sourceWithCaret = "using Avalonia.Controls;\n\nstate ObservableCollec| items = default;\n\n<StackPanel/>";
        var position = sourceWithCaret.IndexOf('|');
        var source = sourceWithCaret.Remove(position, 1);
        WithWorkspace(source, (workspace, context, document) =>
        {
            // This fixture must exercise Roslyn imports, not the native markup type catalog.
            var native = workspace.LanguageServices.Completion.GetCompletions(document, context, position);
            Assert.DoesNotContain(native.Items, item => item.DisplayText == "ObservableCollection");

            var projected = workspace.LanguageServices.ProjectedCSharp.GetCompletionsAsync(document, context, position,
                new(true, false, '\0') { IncludeCanonicalChanges = true }).GetAwaiter().GetResult();
            Assert.NotNull(projected);
            var item = Assert.Single(projected.Value.Items, item => item.DisplayText == "ObservableCollection");
            Assert.NotNull(item.Change);
            var changed = SourceText.From(source).WithChanges(item.Change.Changes).ToString();
            Assert.Contains("using System.Collections.ObjectModel;", changed, StringComparison.Ordinal);
            Assert.Contains("state ObservableCollection items = default;", changed, StringComparison.Ordinal);
            Assert.Equal(changed.IndexOf("ObservableCollection", StringComparison.Ordinal) + "ObservableCollection".Length,
                item.Change.NewPosition);
        });
    }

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
